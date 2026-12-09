using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Data layout of TIAO Engineering (ROADMAP section R), one folder per project:
    /// <code>
    /// &lt;root&gt;\                       default %USERPROFILE%\Documents\TIAO
    ///   Catalog\&lt;Catalog&gt;.db (+ &lt;Catalog&gt;.files\)      shared by all projects
    ///   &lt;Project&gt;\
    ///     Hardware\&lt;Project&gt;.db (+ &lt;Project&gt;.aml golden)
    ///     Program\ProgramBlocks.db + blocks\ types\ tags\ (SimaticML)
    ///     Csv\*.csv
    /// </code>
    /// Root resolution: TIAO_ROOT environment variable, then <see cref="TiaoSettings.DataRoot"/>,
    /// then Documents\TIAO.
    /// </summary>
    public static class TiaoPaths
    {
        public const string RootVariable = "TIAO_ROOT";
        public const string DefaultFolderName = "TIAO";
        public const string HardwareFolderName = "Hardware";
        public const string CatalogFolderName = "Catalog";
        public const string ProgramFolderName = "Program";
        public const string CsvFolderName = "Csv";
        public const string ProgramBlocksFileName = "ProgramBlocks.db";
        public const string BlocksFolderName = "blocks";
        public const string DbExtension = ".db";
        public const string CatalogFilesSuffix = ".files";

        /// <summary>Data folders of a project.</summary>
        public static readonly string[] ProjectFolderNames = { HardwareFolderName, ProgramFolderName, CsvFolderName };

        /// <summary>Names a project cannot take (they are folders of the root).</summary>
        private static readonly string[] ReservedNames = { CatalogFolderName };

        /// <summary>Documents\TIAO of the current user.</summary>
        public static string DefaultRoot => Path.Combine(AppPaths.DocumentsDirectory, DefaultFolderName);

        /// <summary>Root in use, from the environment, the shared settings or the default.</summary>
        public static string Root => ResolveRoot(TiaoSettings.Load());

        public static string ResolveRoot(TiaoSettings settings)
        {
            string? fromEnvironment = Environment.GetEnvironmentVariable(RootVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment))
                return Path.GetFullPath(fromEnvironment!.Trim());
            if (!string.IsNullOrWhiteSpace(settings.DataRoot))
                return Path.GetFullPath(settings.DataRoot!.Trim());
            return DefaultRoot;
        }

        /// <summary>Where the root came from, for display.</summary>
        public static string RootSource(TiaoSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RootVariable)))
                return $"environment variable {RootVariable}";
            if (!string.IsNullOrWhiteSpace(settings.DataRoot))
                return $"settings ({TiaoSettings.FilePath})";
            return "default";
        }

        // ------------------------------------------------------------------ root folders

        public static string CatalogDir => Path.Combine(Root, CatalogFolderName);

        /// <summary>Creates the root and its Catalog folder. Returns the root.</summary>
        public static string EnsureFolders()
        {
            string root = Root;
            Directory.CreateDirectory(Path.Combine(root, CatalogFolderName));
            return root;
        }

        /// <summary>Project folders of the root: folders (other than Catalog) holding Hardware, Program or Csv.</summary>
        public static List<string> ListProjects()
        {
            string root = Root;
            if (!Directory.Exists(root))
                return new List<string>();
            return Directory.GetDirectories(root)
                .Select(Path.GetFileName)
                .Where(name => !IsReserved(name!)
                               && ProjectFolderNames.Any(f => Directory.Exists(Path.Combine(root, name!, f))))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList()!;
        }

        // ------------------------------------------------------------------ per project

        /// <summary>&lt;root&gt;\&lt;Project&gt;</summary>
        public static string ProjectDir(string projectName) => Path.Combine(Root, ProjectFolder(projectName));

        /// <summary>&lt;Project&gt;\Hardware</summary>
        public static string HardwareDir(string projectName) => Path.Combine(ProjectDir(projectName), HardwareFolderName);

        /// <summary>&lt;Project&gt;\Hardware\&lt;Project&gt;.db</summary>
        public static string HardwareDb(string projectName) =>
            Path.Combine(HardwareDir(projectName), SafeName(projectName) + DbExtension);

        /// <summary>&lt;Project&gt;\Hardware\&lt;Project&gt;.aml: CAx "golden" export of the source project, used to
        /// recreate GSD devices (no gsdml licence needed) when generating from the hardware .db.</summary>
        public static string HardwareGoldenAml(string projectName) =>
            Path.Combine(HardwareDir(projectName), SafeName(projectName) + ".aml");

        /// <summary>&lt;Project&gt;\Program</summary>
        public static string ProgramProjectDir(string projectName) =>
            Path.Combine(ProjectDir(projectName), ProgramFolderName);

        /// <summary>&lt;Project&gt;\Program\ProgramBlocks.db</summary>
        public static string ProgramBlocksDb(string projectName) =>
            Path.Combine(ProgramProjectDir(projectName), ProgramBlocksFileName);

        /// <summary>&lt;Project&gt;\Program\blocks (SimaticML files, TIA folder tree kept below it).</summary>
        public static string ProgramBlocksXmlDir(string projectName) =>
            Path.Combine(ProgramProjectDir(projectName), BlocksFolderName);

        /// <summary>&lt;Project&gt;\Csv</summary>
        public static string CsvProjectDir(string projectName) =>
            Path.Combine(ProjectDir(projectName), CsvFolderName);

        /// <summary>
        /// Project name of a data folder or file of the layout:
        /// &lt;P&gt;\Program, &lt;P&gt;\Csv, &lt;P&gt;\Hardware\&lt;P&gt;.db -> &lt;P&gt;. Otherwise the folder / file name.
        /// </summary>
        public static string ProjectNameOfPath(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd('\\', '/');
            if (File.Exists(full) || Path.HasExtension(full) && !Directory.Exists(full))
                return Path.GetFileNameWithoutExtension(full);
            string name = Path.GetFileName(full);
            if (ProjectFolderNames.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
                return Path.GetFileName(Path.GetDirectoryName(full)!);
            return name;
        }

        // ------------------------------------------------------------------ catalog

        /// <summary>Catalog\&lt;Catalog&gt;.db</summary>
        public static string CatalogDb(string catalogName) =>
            Path.Combine(CatalogDir, SafeName(catalogName) + DbExtension);

        /// <summary>Catalog\&lt;Catalog&gt;.files (approved extra files next to a catalog source .db).</summary>
        public static string CatalogFilesDir(string catalogName) =>
            Path.Combine(CatalogDir, SafeName(catalogName) + CatalogFilesSuffix);

        // ------------------------------------------------------------------ names

        /// <summary>
        /// Project name from a TIA project path (.ap21 file or its folder) or a plain name:
        /// "C:\Automation\AE82\AE82.ap21" -> "AE82".
        /// </summary>
        public static string ProjectNameFrom(string projectPathOrName)
        {
            string value = (projectPathOrName ?? string.Empty).Trim().TrimEnd('\\', '/');
            string name = Path.GetExtension(value).StartsWith(".ap", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(value)
                : Path.GetFileName(value);
            return SafeName(name);
        }

        /// <summary>A name usable as a file/folder name: invalid characters become '_'.</summary>
        public static string SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("A project or catalog name is required.", nameof(name));
            char[] invalid = Path.GetInvalidFileNameChars();
            string safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
            if (safe.Length == 0 || safe.All(c => c == '_'))
                throw new ArgumentException($"'{name}' cannot be used as a file name.", nameof(name));
            return safe;
        }

        private static string ProjectFolder(string projectName)
        {
            string safe = SafeName(projectName);
            if (IsReserved(safe))
                throw new ArgumentException($"'{projectName}' cannot be used as a project name (reserved folder).", nameof(projectName));
            return safe;
        }

        private static bool IsReserved(string name) =>
            ReservedNames.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase));
    }
}
