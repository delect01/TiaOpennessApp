using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Program of one TIA project (ROADMAP R2), kept in a folder:
    /// <code>
    /// Program\&lt;P&gt;\ProgramBlocks.db       structure: one row per block / UDT / tag table
    ///              blocks\&lt;PLC&gt;\&lt;group&gt;\...\&lt;Block&gt;.xml
    ///              types\&lt;PLC&gt;\...\&lt;UDT&gt;.xml
    ///              tags\&lt;PLC&gt;\...\&lt;TagTable&gt;.xml
    /// </code>
    /// The XML files are SimaticML exactly as exported by TIA. Each row stores the relative file
    /// path, its SHA-256 and size, so changed or missing files can be detected.
    /// Schema version in <c>PRAGMA user_version</c>: v2 adds the package origin columns
    /// (package_id, package_version, package_sha256; ROADMAP B3). v1 files are still read.
    /// </summary>
    public static class ProgramDbService
    {
        public const int CurrentSchemaVersion = 2;
        public const string BlocksCsvFileName = "Blocks.csv";

        /// <summary>Folders below a program folder that hold SimaticML files.</summary>
        public static readonly string[] XmlFolders = { "blocks", "types", "tags" };

        public static class InfoKeys
        {
            public const string CreatedUtc = "created_utc";
            public const string Source = "source";
            public const string ProjectName = "project_name";
        }

        /// <summary>
        /// A project name ("AE82") becomes Program\AE82; a folder path or a ProgramBlocks.db path
        /// is used as is (the folder of the .db).
        /// </summary>
        public static string ResolveProgramDir(string projectOrPath)
        {
            string value = projectOrPath.Trim();
            if (value.EndsWith(TiaoPaths.DbExtension, StringComparison.OrdinalIgnoreCase))
                return Path.GetDirectoryName(Path.GetFullPath(value))!;
            if (value.IndexOf(Path.DirectorySeparatorChar) >= 0 || value.IndexOf(Path.AltDirectorySeparatorChar) >= 0)
                return Path.GetFullPath(value);
            return TiaoPaths.ProgramProjectDir(value);
        }

        public static string DbPathOf(string programDir) => Path.Combine(programDir, TiaoPaths.ProgramBlocksFileName);

        // ------------------------------------------------------------------ write / read

        /// <summary>
        /// Creates ProgramBlocks.db in <paramref name="programDir"/> (replacing an existing one)
        /// from the block list; the XML files must already be in that folder.
        /// </summary>
        public static ProgramDbSummary Write(string programDir, IReadOnlyList<BlockSpec> blocks, string? source, string? projectName)
        {
            string dbPath = DbPathOf(programDir);
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
                File.Delete(dbPath);

            var summary = new ProgramDbSummary { DbPath = dbPath };
            using (var db = Open(dbPath, create: true))
            using (SqliteTransaction tx = db.BeginTransaction())
            {
                SetInfo(db, tx, InfoKeys.CreatedUtc, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                SetInfo(db, tx, InfoKeys.Source, source);
                SetInfo(db, tx, InfoKeys.ProjectName, projectName);

                int order = 0;
                foreach (BlockSpec b in blocks)
                {
                    string file = Path.Combine(programDir, b.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                    string? hash = null;
                    long? size = null;
                    if (File.Exists(file))
                    {
                        hash = Sha256(file);
                        size = new FileInfo(file).Length;
                    }
                    else
                    {
                        summary.MissingFiles.Add(b.SourceFile);
                    }

                    using (SqliteCommand cmd = db.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText =
                            "INSERT INTO blocks (sort_order, device, group_path, kind, name, namespace, number, auto_number, " +
                            "block_type, language, memory_layout, title, comment, source_file, sha256, size, " +
                            "package_id, package_version, package_sha256) VALUES " +
                            "(@o, @dev, @grp, @kind, @name, @ns, @num, @auto, @type, @lang, @mem, @title, @comment, @file, @hash, @size, " +
                            "@pkg, @pkgver, @pkgsha);";
                        cmd.Parameters.AddWithValue("@o", order++);
                        cmd.Parameters.AddWithValue("@dev", b.Device);
                        cmd.Parameters.AddWithValue("@grp", b.GroupPath ?? string.Empty);
                        cmd.Parameters.AddWithValue("@kind", string.IsNullOrWhiteSpace(b.Kind) ? "Block" : b.Kind);
                        cmd.Parameters.AddWithValue("@name", b.Name);
                        cmd.Parameters.AddWithValue("@ns", Db(b.Namespace));
                        cmd.Parameters.AddWithValue("@num", (object?)b.Number ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@auto", b.AutoNumber == null ? DBNull.Value : (object)(b.AutoNumber.Value ? 1 : 0));
                        cmd.Parameters.AddWithValue("@type", Db(b.BlockType));
                        cmd.Parameters.AddWithValue("@lang", Db(b.ProgrammingLanguage));
                        cmd.Parameters.AddWithValue("@mem", Db(b.MemoryLayout));
                        cmd.Parameters.AddWithValue("@title", Db(b.Title));
                        cmd.Parameters.AddWithValue("@comment", Db(b.Comment));
                        cmd.Parameters.AddWithValue("@file", b.SourceFile.Replace('\\', '/'));
                        cmd.Parameters.AddWithValue("@hash", (object?)hash ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@size", (object?)size ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@pkg", Db(b.PackageId));
                        cmd.Parameters.AddWithValue("@pkgver", Db(b.PackageVersion));
                        cmd.Parameters.AddWithValue("@pkgsha", Db(b.PackageSha256));
                        cmd.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
            FillCounts(summary, blocks);
            return summary;
        }

        /// <summary>Reads the blocks in their stored order (the order generation imports them in).</summary>
        public static ProgramDbContent Read(string programDir)
        {
            string dbPath = DbPathOf(programDir);
            if (!File.Exists(dbPath))
                throw new FileNotFoundException($"Program database not found: {dbPath}", dbPath);

            var content = new ProgramDbContent { ProgramDir = programDir, DbPath = dbPath };
            using (var db = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False"))
            {
                db.Open();
                int version = Convert.ToInt32(Scalar(db, "PRAGMA user_version;") ?? 0, CultureInfo.InvariantCulture);
                if (Convert.ToInt64(Scalar(db, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('kits', 'block_packages');") ?? 0L,
                        CultureInfo.InvariantCulture) > 0)
                    throw new InvalidDataException($"{dbPath} was opened as a catalog source by mistake and changed into a catalog. " +
                                                   "Extract the program again (the XML files are not affected).");
                if (version < 1 || version > CurrentSchemaVersion)
                    throw new InvalidDataException($"{dbPath}: schema v{version} is not supported (this version reads v1 to " +
                                                   $"v{CurrentSchemaVersion}; it may have been written by a newer TIAO).");
                bool hasOrigin = version >= 2;

                using (SqliteCommand info = db.CreateCommand())
                {
                    info.CommandText = "SELECT key, value FROM program_info;";
                    using (SqliteDataReader r = info.ExecuteReader())
                        while (r.Read())
                            content.Info[r.GetString(0)] = r.IsDBNull(1) ? string.Empty : r.GetString(1);
                }

                using (SqliteCommand cmd = db.CreateCommand())
                {
                    cmd.CommandText =
                        "SELECT device, group_path, kind, name, namespace, number, auto_number, block_type, language, " +
                        "memory_layout, title, comment, source_file, sha256" +
                        (hasOrigin ? ", package_id, package_version, package_sha256" : string.Empty) +
                        " FROM blocks ORDER BY sort_order;";
                    using (SqliteDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            content.Blocks.Add(new BlockSpec
                            {
                                Device = r.GetString(0),
                                GroupPath = Text(r, 1),
                                Kind = Text(r, 2),
                                Name = r.GetString(3),
                                Namespace = Text(r, 4),
                                Number = r.IsDBNull(5) ? (int?)null : r.GetInt32(5),
                                AutoNumber = r.IsDBNull(6) ? (bool?)null : r.GetInt64(6) != 0,
                                BlockType = Text(r, 7),
                                ProgrammingLanguage = Text(r, 8),
                                MemoryLayout = Text(r, 9),
                                Title = Text(r, 10),
                                Comment = Text(r, 11),
                                SourceFile = Text(r, 12),
                                PackageId = hasOrigin ? Text(r, 14) : string.Empty,
                                PackageVersion = hasOrigin ? Text(r, 15) : string.Empty,
                                PackageSha256 = hasOrigin ? Text(r, 16) : string.Empty,
                            });
                            content.Hashes.Add(r.IsDBNull(13) ? null : r.GetString(13));
                        }
                    }
                }
            }
            return content;
        }

        /// <summary>Compares the stored hashes with the XML files: missing and changed files.</summary>
        public static ProgramCheck Check(ProgramDbContent content)
        {
            var check = new ProgramCheck();
            for (int i = 0; i < content.Blocks.Count; i++)
            {
                BlockSpec b = content.Blocks[i];
                string file = Path.Combine(content.ProgramDir, b.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file))
                    check.Missing.Add(b.SourceFile);
                else if (content.Hashes[i] != null && !string.Equals(content.Hashes[i], Sha256(file), StringComparison.OrdinalIgnoreCase))
                    check.Changed.Add(b.SourceFile);
            }
            return check;
        }

        // ------------------------------------------------------------------ CSV conversions

        /// <summary>
        /// Program folder -> self-contained CSV folder: Blocks.csv + copies of blocks\, types\, tags\
        /// (usable as the documents folder of --generate-blocks).
        /// </summary>
        public static ProgramDbSummary ToCsv(string programDir, string outputDir)
        {
            ProgramDbContent content = Read(programDir);
            Directory.CreateDirectory(outputDir);
            foreach (string folder in XmlFolders)
            {
                string target = Path.Combine(outputDir, folder);
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                CopyDirectory(Path.Combine(programDir, folder), target);
            }
            new CsvGenerationWriter(outputDir).WriteBlocks(content.Blocks);

            var summary = new ProgramDbSummary { DbPath = content.DbPath };
            summary.MissingFiles.AddRange(Check(content).Missing);
            FillCounts(summary, content.Blocks);
            return summary;
        }

        /// <summary>
        /// CSV folder (Blocks.csv + blocks\, types\, tags\) -> program folder. The new folder is
        /// built next to the target and only replaces it when reading succeeds; the previous
        /// folder is kept as &lt;P&gt;.bak.
        /// </summary>
        public static ProgramDbSummary FromCsv(string csvDir, string programDir, List<ParseIssue> issues)
        {
            string blocksCsv = Path.Combine(csvDir, BlocksCsvFileName);
            if (!File.Exists(blocksCsv))
            {
                issues.Add(new ParseIssue { Source = BlocksCsvFileName, Message = $"Not found: {blocksCsv}" });
                return new ProgramDbSummary();
            }
            GenerationParseResult parse = new CsvGenerationReader(
                Path.Combine(csvDir, "Devices.csv"), Path.Combine(csvDir, "Modules.csv"), Path.Combine(csvDir, "Subnets.csv"),
                Path.Combine(csvDir, "Interfaces.csv"), Path.Combine(csvDir, "IoTags.csv"),
                Path.Combine(csvDir, "ModuleAddresses.csv"), blocksCsv)
            {
                HardwareOptional = true,
            }.Read();
            // Only Blocks.csv matters here: drop the notes about the (optional) hardware files.
            issues.AddRange(parse.Issues.Where(i => string.Equals(i.Source, BlocksCsvFileName, StringComparison.OrdinalIgnoreCase)));
            if (issues.Any(i => i.Level == ParseIssueLevel.Error))
                return new ProgramDbSummary();

            return ReplaceProgramDir(programDir, building =>
            {
                foreach (string folder in XmlFolders)
                    CopyDirectory(Path.Combine(csvDir, folder), Path.Combine(building, folder));
                return parse.Document.Blocks;
            }, source: Path.GetFullPath(csvDir));
        }

        /// <summary>
        /// Builds a program folder in &lt;P&gt;.new with <paramref name="fill"/> (which writes the XML
        /// files and returns the block list), writes ProgramBlocks.db, then swaps it in
        /// (previous folder kept as &lt;P&gt;.bak). On any exception the target is unchanged.
        /// </summary>
        public static ProgramDbSummary ReplaceProgramDir(string programDir, Func<string, IReadOnlyList<BlockSpec>> fill,
            string? source, string? projectName = null)
        {
            string target = Path.GetFullPath(programDir).TrimEnd('\\', '/');
            string building = target + ".new";
            string backup = target + ".bak";
            if (Directory.Exists(building))
                Directory.Delete(building, recursive: true);
            Directory.CreateDirectory(building);

            // Package origins of the current program are kept for the blocks whose XML is unchanged.
            ProgramDbContent? previous = null;
            if (File.Exists(DbPathOf(target)))
            {
                try { previous = Read(target); }
                catch (Exception ex) when (ex is InvalidDataException || ex is SqliteException) { previous = null; }
            }

            ProgramDbSummary summary;
            try
            {
                IReadOnlyList<BlockSpec> blocks = fill(building);
                KeepOrigins(blocks, building, previous);
                summary = Write(building, blocks, source, projectName ?? TiaoPaths.ProjectNameOfPath(target));
            }
            catch
            {
                SqliteConnection.ClearAllPools();
                TryDelete(building);
                throw;
            }

            if (Directory.Exists(target))
            {
                if (Directory.Exists(backup))
                    Directory.Delete(backup, recursive: true);
                Directory.Move(target, backup);
                summary.BackupDir = backup;
            }
            Directory.Move(building, target);
            summary.DbPath = DbPathOf(target);
            return summary;
        }

        // ------------------------------------------------------------------ schema

        private static SqliteConnection Open(string path, bool create)
        {
            var db = new SqliteConnection($"Data Source={path};Mode={(create ? "ReadWriteCreate" : "ReadWrite")};Pooling=False");
            db.Open();
            Execute(db, null, @"
CREATE TABLE IF NOT EXISTS program_info (
    key   TEXT PRIMARY KEY,
    value TEXT
);
CREATE TABLE IF NOT EXISTS blocks (
    id            INTEGER PRIMARY KEY,
    sort_order    INTEGER NOT NULL,
    device        TEXT NOT NULL,
    group_path    TEXT NOT NULL DEFAULT '',
    kind          TEXT NOT NULL DEFAULT 'Block',
    name          TEXT NOT NULL,
    namespace     TEXT,
    number        INTEGER,
    auto_number   INTEGER,
    block_type    TEXT,
    language      TEXT,
    memory_layout TEXT,
    title         TEXT,
    comment       TEXT,
    source_file   TEXT NOT NULL,
    sha256        TEXT,
    size          INTEGER,
    package_id      TEXT,
    package_version TEXT,
    package_sha256  TEXT
);
CREATE INDEX IF NOT EXISTS ix_blocks_device_name ON blocks (device, kind, name);
CREATE VIEW IF NOT EXISTS program_tree AS
    SELECT device, kind, group_path, COUNT(*) AS items
    FROM blocks GROUP BY device, kind, group_path;
PRAGMA user_version = " + CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture) + ";");
            return db;
        }

        // ------------------------------------------------------------------ helpers

        private static void FillCounts(ProgramDbSummary summary, IEnumerable<BlockSpec> blocks)
        {
            foreach (BlockSpec b in blocks)
            {
                string kind = string.IsNullOrWhiteSpace(b.Kind) ? "Block" : b.Kind;
                summary.ByKind[kind] = summary.ByKind.TryGetValue(kind, out int n) ? n + 1 : 1;
                summary.Devices.Add(b.Device);
                summary.Groups.Add(b.Device + "/" + b.GroupPath);
            }
        }

        public static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        /// <summary>Key of a block for package origins: PLC, kind and name.</summary>
        internal static string OriginKey(BlockSpec b) =>
            $"{b.Device}|{(string.IsNullOrEmpty(b.Kind) ? "Block" : b.Kind)}|{b.Name}".ToUpperInvariant();

        /// <summary>
        /// A block without a package origin keeps the one it had in <paramref name="previous"/> (same PLC, kind
        /// and name) when its XML has the same content (<see cref="SimaticMlCompare.ContentHash"/>: export time
        /// and number ignored), e.g. when the program is extracted again from TIA after generation.
        /// </summary>
        private static void KeepOrigins(IReadOnlyList<BlockSpec> blocks, string building, ProgramDbContent? previous)
        {
            if (previous == null)
                return;
            var origins = previous.Blocks.Where(b => !string.IsNullOrEmpty(b.PackageId))
                .GroupBy(OriginKey).ToDictionary(g => g.Key, g => g.First());
            if (origins.Count == 0)
                return;
            foreach (BlockSpec b in blocks.Where(b => string.IsNullOrEmpty(b.PackageId)))
            {
                if (!origins.TryGetValue(OriginKey(b), out BlockSpec? old))
                    continue;
                string newFile = Path.Combine(building, b.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                string oldFile = Path.Combine(previous.ProgramDir, old.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (!File.Exists(newFile) || !File.Exists(oldFile)
                        || SimaticMlCompare.ContentHash(newFile) != SimaticMlCompare.ContentHash(oldFile))
                        continue;
                }
                catch (System.Xml.XmlException)
                {
                    continue;
                }
                b.PackageId = old.PackageId;
                b.PackageVersion = old.PackageVersion;
                b.PackageSha256 = old.PackageSha256;
            }
        }

        internal static void CopyDirectory(string source, string target)
        {
            if (!Directory.Exists(source))
                return;
            Directory.CreateDirectory(target);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(target, dir.Substring(source.Length).TrimStart('\\', '/')));
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(target, file.Substring(source.Length).TrimStart('\\', '/')), overwrite: true);
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static object Db(string? value) => string.IsNullOrEmpty(value) ? DBNull.Value : (object)value!;

        private static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? string.Empty : r.GetString(i);

        private static void SetInfo(SqliteConnection db, SqliteTransaction tx, string key, string? value)
        {
            using (SqliteCommand cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO program_info (key, value) VALUES (@k, @v) " +
                                  "ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
                cmd.Parameters.AddWithValue("@k", key);
                cmd.Parameters.AddWithValue("@v", (object?)value ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }
        }

        private static void Execute(SqliteConnection db, SqliteTransaction? tx, string sql)
        {
            using (SqliteCommand cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        private static object? Scalar(SqliteConnection db, string sql)
        {
            using (SqliteCommand cmd = db.CreateCommand())
            {
                cmd.CommandText = sql;
                return cmd.ExecuteScalar();
            }
        }
    }

    public sealed class ProgramDbSummary
    {
        public string DbPath { get; set; } = string.Empty;
        public string? BackupDir { get; set; }
        public Dictionary<string, int> ByKind { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Devices { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Groups { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> MissingFiles { get; } = new List<string>();
    }

    public sealed class ProgramDbContent
    {
        public string ProgramDir { get; set; } = string.Empty;
        public string DbPath { get; set; } = string.Empty;
        public Dictionary<string, string> Info { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<BlockSpec> Blocks { get; } = new List<BlockSpec>();
        public List<string?> Hashes { get; } = new List<string?>();
    }

    public sealed class ProgramCheck
    {
        public List<string> Missing { get; } = new List<string>();
        public List<string> Changed { get; } = new List<string>();
        public bool IsClean => Missing.Count == 0 && Changed.Count == 0;
    }
}
