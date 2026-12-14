using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// <c>&lt;root&gt;\&lt;Project&gt;\project.json</c>: ties the hardware database and the program
    /// database of one TIAO project together (ROADMAP R, decision 2026-12-14). It is derived from
    /// the two databases, never edited by hand, and rewritten only when its content changes.
    /// </summary>
    public sealed class ProjectManifest
    {
        public const string FileName = "project.json";
        public const int CurrentSchema = 1;

        public int Schema { get; set; } = CurrentSchema;
        public string Name { get; set; } = string.Empty;

        /// <summary>Hardware database, relative to the project folder (null if none yet).</summary>
        public string? HardwareDb { get; set; }

        /// <summary>Program database, relative to the project folder (null if none yet).</summary>
        public string? ProgramDb { get; set; }

        /// <summary>Catalog version recorded in the hardware database.</summary>
        public string? CatalogVersion { get; set; }

        public int HardwareDeviceCount { get; set; }

        /// <summary>PLC names used by the program (the device column of its blocks), sorted.</summary>
        public List<string> ProgramDevices { get; set; } = new List<string>();

        public int ProgramBlockCount { get; set; }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };

        /// <summary>Project folder of a project name.</summary>
        public static string ProjectDirOf(string projectName) => TiaoPaths.ProjectDir(projectName);

        public static string PathOf(string projectDir) => Path.Combine(projectDir, FileName);

        /// <summary>Builds the manifest of a project from its databases (missing ones are left empty).</summary>
        public static ProjectManifest Build(string projectName)
        {
            var manifest = new ProjectManifest { Name = projectName };

            string hardwareDb = TiaoPaths.HardwareDb(projectName);
            if (File.Exists(hardwareDb))
            {
                manifest.HardwareDb = RelativeTo(ProjectDirOf(projectName), hardwareDb);
                using var connection = Open(hardwareDb);
                manifest.HardwareDeviceCount = ScalarInt(connection, "SELECT COUNT(*) FROM devices;");
                manifest.CatalogVersion = ScalarText(connection,
                    "SELECT value FROM project_info WHERE key = 'catalog_version';");
            }

            string programDb = TiaoPaths.ProgramBlocksDb(projectName);
            if (File.Exists(programDb))
            {
                manifest.ProgramDb = RelativeTo(ProjectDirOf(projectName), programDb);
                using var connection = Open(programDb);
                manifest.ProgramBlockCount = ScalarInt(connection, "SELECT COUNT(*) FROM blocks;");
                manifest.ProgramDevices = ReadTexts(connection,
                    "SELECT DISTINCT device FROM blocks WHERE device IS NOT NULL AND device <> '' ORDER BY device;");
            }

            return manifest;
        }

        /// <summary>
        /// Rewrites <c>project.json</c> of every project in the root when its content changed.
        /// Returns the names of the projects whose manifest was written.
        /// </summary>
        public static List<string> RefreshAll()
        {
            var written = new List<string>();
            foreach (string name in TiaoPaths.ListProjects())
            {
                try
                {
                    if (Refresh(name))
                        written.Add(name);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SqliteException)
                {
                    // A database that cannot be read must not break the command that changed another one.
                }
            }
            return written;
        }

        /// <summary>Writes the manifest of one project if its content differs from the file. True if written.</summary>
        public static bool Refresh(string projectName)
        {
            string dir = ProjectDirOf(projectName);
            if (!Directory.Exists(dir))
                return false;

            ProjectManifest manifest = Build(projectName);
            string json = JsonSerializer.Serialize(manifest, JsonOptions);

            string path = PathOf(dir);
            if (File.Exists(path) && string.Equals(File.ReadAllText(path), json, StringComparison.Ordinal))
                return false;

            File.WriteAllText(path, json);
            return true;
        }

        /// <summary>Reads the manifest of a project, or null when there is none.</summary>
        public static ProjectManifest? Read(string projectName)
        {
            string path = PathOf(ProjectDirOf(projectName));
            if (!File.Exists(path))
                return null;
            return JsonSerializer.Deserialize<ProjectManifest>(File.ReadAllText(path), JsonOptions);
        }

        /// <summary>
        /// Checks that the PLCs of a program exist in the hardware database of the same project.
        /// Errors: PLCs used by the program but missing from the hardware. Warnings: no hardware database yet.
        /// </summary>
        public static ProgramLinkCheck CheckProgramLink(string programDir)
        {
            var check = new ProgramLinkCheck();
            string projectDir = Path.GetDirectoryName(Path.GetFullPath(programDir).TrimEnd('\\', '/')) ?? string.Empty;
            string projectName = Path.GetFileName(projectDir);

            string programDb = Path.Combine(programDir, TiaoPaths.ProgramBlocksFileName);
            if (!File.Exists(programDb))
            {
                check.Errors.Add($"Program database not found: {programDb}");
                return check;
            }

            List<string> programDevices;
            using (SqliteConnection program = Open(programDb))
                programDevices = ReadTexts(program,
                    "SELECT DISTINCT device FROM blocks WHERE device IS NOT NULL AND device <> '' ORDER BY device;");

            string hardwareDb = TiaoPaths.HardwareDb(projectName);
            if (!File.Exists(hardwareDb))
            {
                check.Warnings.Add($"No hardware database in project '{projectName}': PLCs {string.Join(", ", programDevices)} not checked.");
                return check;
            }

            HashSet<string> hardware;
            using (SqliteConnection connection = Open(hardwareDb))
                hardware = new HashSet<string>(ReadTexts(connection, "SELECT device_name FROM devices;"), StringComparer.OrdinalIgnoreCase);

            foreach (string plc in programDevices)
            {
                if (!hardware.Contains(plc))
                    check.Errors.Add($"PLC '{plc}' is used by the program but is not in the hardware of project '{projectName}'.");
            }
            return check;
        }

        // ------------------------------------------------------------------ helpers

        private static SqliteConnection Open(string path)
        {
            var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
            connection.Open();
            return connection;
        }

        private static int ScalarInt(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            object? value = command.ExecuteScalar();
            return value == null || value is DBNull ? 0 : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string? ScalarText(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            object? value = command.ExecuteScalar();
            return value == null || value is DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static List<string> ReadTexts(SqliteConnection connection, string sql)
        {
            var list = new List<string>();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0))
                    list.Add(reader.GetString(0));
            }
            return list;
        }

        /// <summary>Path of <paramref name="path"/> relative to <paramref name="projectDir"/>, with '/' separators.</summary>
        private static string RelativeTo(string projectDir, string path)
        {
            string root = Path.GetFullPath(projectDir).TrimEnd('\\', '/') + "\\";
            string full = Path.GetFullPath(path);
            string rel = full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
            return rel.Replace('\\', '/');
        }
    }

    /// <summary>Result of <see cref="ProjectManifest.CheckProgramLink"/>.</summary>
    public sealed class ProgramLinkCheck
    {
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool Ok => Errors.Count == 0;
    }
}
