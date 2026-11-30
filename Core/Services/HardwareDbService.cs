using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Models.Database;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// TIA-independent operations on the TIAO hardware databases (Hardware\&lt;P&gt;.db) and the
    /// hardware catalog databases (Catalog\&lt;C&gt;.db): CSV conversions in both directions and
    /// merging new types into a catalog. (ROADMAP R1)
    /// </summary>
    public static class HardwareDbService
    {
        public const string CatalogCsvFileName = "Catalog.csv";
        public const string BackupSuffix = ".bak";

        /// <summary>
        /// A project name ("AE82") becomes Hardware\AE82.db; a value with a folder or a .db
        /// extension is used as a path.
        /// </summary>
        public static string ResolveHardwareDb(string projectOrPath) =>
            LooksLikePath(projectOrPath, TiaoPaths.DbExtension)
                ? Path.GetFullPath(projectOrPath)
                : TiaoPaths.HardwareDb(projectOrPath);

        /// <summary>A catalog name ("Catalog") becomes Catalog\Catalog.db; a path is used as is.</summary>
        public static string ResolveCatalogDb(string catalogOrPath) =>
            LooksLikePath(catalogOrPath, TiaoPaths.DbExtension)
                ? Path.GetFullPath(catalogOrPath)
                : TiaoPaths.CatalogDb(catalogOrPath);

        /// <summary>Project name of a hardware .db (its file name without extension).</summary>
        public static string ProjectNameOf(string hardwareDb) => Path.GetFileNameWithoutExtension(hardwareDb);

        // ------------------------------------------------------------------ .db -> CSV

        /// <summary>
        /// Writes the CSV documents of a hardware .db (Devices, Modules, Subnets, Interfaces,
        /// ModuleAddresses, IoTags, Blocks if any) plus Catalog.csv into one folder.
        /// </summary>
        public static DbExportResult ToCsv(string hardwareDb, string outputDir) =>
            new DatabaseExportService().ExportToCsv(hardwareDb, outputDir, Path.Combine(outputDir, CatalogCsvFileName));

        // ------------------------------------------------------------------ CSV -> .db

        /// <summary>
        /// Builds a hardware .db from a CSV folder (the six documents + Catalog.csv, or
        /// <paramref name="catalogCsv"/>). The new database is built next to the target and only
        /// replaces it when the import succeeds; the previous file is kept as &lt;name&gt;.db.bak.
        /// </summary>
        public static DbImportResult FromCsv(string csvDir, string hardwareDb, string? catalogCsv = null, string? source = null)
        {
            string target = Path.GetFullPath(hardwareDb);
            string catalog = catalogCsv ?? Path.Combine(csvDir, CatalogCsvFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            string building = target + ".new";
            DbImportResult result = new DatabaseImportService().ImportFromImports(building, csvDir, catalog, includeBlocks: false);
            if (!result.Success)
            {
                DeleteDatabase(building);
                result.DbPath = target;
                return result;
            }

            if (source != null)
            {
                using (var db = ProjectDatabase.Open(building))
                    ProjectDatabase.SetInfo(db, null, ProjectDatabase.InfoKeys.Source, source);
            }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            if (File.Exists(target))
            {
                string backup = target + BackupSuffix;
                DeleteDatabase(backup);
                File.Move(target, backup);
                result.Warnings.Add($"Previous database kept as {backup}");
            }
            DeleteSidecars(target);
            File.Move(building, target);
            DeleteSidecars(building);
            result.DbPath = target;
            return result;
        }

        // ------------------------------------------------------------------ catalog .db

        /// <summary>
        /// Adds the types that a catalog .db does not have yet (same rule as Catalog.csv:
        /// key = type key + TIA version). Existing types and kits are left untouched.
        /// Creates the .db if it does not exist.
        /// </summary>
        public static CatalogMergeResult MergeIntoCatalogDb(string catalogDb, IReadOnlyList<CatalogEntry> candidates)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(catalogDb))!);
            using (var db = CatalogDatabase.Open(catalogDb, create: true))
            {
                List<CatalogEntry> existing = CatalogDatabase.LoadTypes(db);
                List<CatalogEntry> merged = CatalogService.Merge(existing, candidates.ToList());
                // The .db keys types by type key only: a second TIA version of a known type key
                // cannot be stored and is reported instead.
                var known = new HashSet<string>(existing.Select(t => t.TypeKey), StringComparer.OrdinalIgnoreCase);
                var toAdd = new List<CatalogEntry>();
                var skipped = new List<string>();
                foreach (CatalogEntry entry in merged.Skip(existing.Count))
                {
                    if (known.Add(entry.TypeKey))
                        toAdd.Add(entry);
                    else
                        skipped.Add($"{entry.TypeKey} (TIA {entry.TiaVersion})");
                }
                CatalogDatabase.UpsertTypes(db, toAdd);
                return new CatalogMergeResult
                {
                    CatalogDb = Path.GetFullPath(catalogDb),
                    Existing = existing.Count,
                    Candidates = candidates.Count,
                    Added = toAdd.Select(t => t.TypeKey).ToList(),
                    Skipped = skipped,
                    Kits = CatalogDatabase.LoadKits(db).Count,
                };
            }
        }

        /// <summary>
        /// Types of a catalog: from a catalog .db (source or published), a project hardware .db (the
        /// types it uses) or a Catalog.csv. Throws <see cref="InvalidDataException"/> for another .db.
        /// </summary>
        public static List<CatalogEntry> LoadCatalogTypes(string catalogPath)
        {
            if (!File.Exists(catalogPath))
                throw new FileNotFoundException($"Catalog not found: {catalogPath}", catalogPath);
            if (!catalogPath.EndsWith(TiaoPaths.DbExtension, StringComparison.OrdinalIgnoreCase))
                return CatalogService.Load(catalogPath);

            using (var db = CatalogDatabase.OpenReadOnly(catalogPath))
            {
                if (HasTable(db, "types"))
                    return CatalogDatabase.LoadTypes(db);
                if (HasTable(db, "catalog") && HasTable(db, "devices"))
                    return HardwareDbTypes(db);
            }
            throw new InvalidDataException(
                $"{catalogPath} is neither a catalog database nor a project hardware database (no types).");
        }

        /// <summary>
        /// Tag templates and PLC data types of a catalog .db (source or published, schema v4+); empty for a
        /// Catalog.csv, a project hardware .db or an older catalog.
        /// </summary>
        public static (List<TiaOpennessApp.Models.Catalog.TagTemplate> Templates, List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> PlcTypes)
            LoadCatalogTagTemplates(string catalogPath)
        {
            var empty = (new List<TiaOpennessApp.Models.Catalog.TagTemplate>(), new List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition>());
            if (!File.Exists(catalogPath) || !catalogPath.EndsWith(TiaoPaths.DbExtension, StringComparison.OrdinalIgnoreCase))
                return empty;
            using (var db = CatalogDatabase.OpenReadOnly(catalogPath))
            {
                if (!HasTable(db, "types"))
                    return empty;
                return (CatalogDatabase.LoadTagTemplates(db), CatalogDatabase.LoadPlcTypes(db));
            }
        }

        /// <summary>Kits of a catalog .db (source or published); empty for a Catalog.csv or a project hardware .db.</summary>
        public static List<TiaOpennessApp.Models.Catalog.KitDefinition> LoadCatalogKits(string catalogPath)
        {
            if (!File.Exists(catalogPath) || !catalogPath.EndsWith(TiaoPaths.DbExtension, StringComparison.OrdinalIgnoreCase))
                return new List<TiaOpennessApp.Models.Catalog.KitDefinition>();
            using (var db = CatalogDatabase.OpenReadOnly(catalogPath))
                return HasTable(db, "kits") ? CatalogDatabase.LoadKits(db) : new List<TiaOpennessApp.Models.Catalog.KitDefinition>();
        }

        private static bool HasTable(Microsoft.Data.Sqlite.SqliteConnection db, string table)
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @t;";
                command.Parameters.AddWithValue("@t", table);
                return Convert.ToInt64(command.ExecuteScalar()) > 0;
            }
        }

        /// <summary>The "catalog" table of a project hardware database.</summary>
        private static List<CatalogEntry> HardwareDbTypes(Microsoft.Data.Sqlite.SqliteConnection db)
        {
            var types = new List<CatalogEntry>();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "SELECT type_key, mlfb, tia_version, description, role, identifier FROM catalog ORDER BY rowid;";
                using (var reader = command.ExecuteReader())
                {
                    string Text(int i) => reader.IsDBNull(i) ? string.Empty : Convert.ToString(reader.GetValue(i)) ?? string.Empty;
                    while (reader.Read())
                    {
                        types.Add(new CatalogEntry
                        {
                            TypeKey = Text(0),
                            Mlfb = Text(1),
                            TiaVersion = Text(2),
                            Description = Text(3),
                            Role = string.Equals(Text(4), "Root", StringComparison.OrdinalIgnoreCase) ? CatalogItemRole.Root : CatalogItemRole.Module,
                            Identifier = Text(5),
                        });
                    }
                }
            }
            return types;
        }

        // ------------------------------------------------------------------ helpers

        private static bool LooksLikePath(string value, string extension) =>
            value.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            || value.IndexOf(Path.DirectorySeparatorChar) >= 0
            || value.IndexOf(Path.AltDirectorySeparatorChar) >= 0;

        private static void DeleteDatabase(string path)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
            DeleteSidecars(path);
        }

        private static void DeleteSidecars(string path)
        {
            foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
                if (File.Exists(path + suffix))
                    File.Delete(path + suffix);
        }
    }

    public sealed class CatalogMergeResult
    {
        public string CatalogDb { get; set; } = string.Empty;
        public int Existing { get; set; }
        public int Candidates { get; set; }
        public List<string> Added { get; set; } = new List<string>();
        public List<string> Skipped { get; set; } = new List<string>();
        public int Kits { get; set; }
    }
}
