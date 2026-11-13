using System;
using System.IO;
using System.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Data layout of the TIAO app (ROADMAP section R):
    /// <code>
    /// &lt;root&gt;\                      default %USERPROFILE%\Documents\TIAO
    ///   Hardware\&lt;Project&gt;.db
    ///   Catalog\&lt;Catalog&gt;.db (+ &lt;Catalog&gt;.files\)
    ///   Program\&lt;Project&gt;\ProgramBlocks.db
    ///   Program\&lt;Project&gt;\blocks\...\&lt;Block&gt;.xml
    ///   Exports\&lt;Project&gt;\*.csv
    /// </code>
    /// Root resolution: TIAO_ROOT environment variable, then <see cref="TiaoSettings.DataRoot"/>,
    /// then Documents\TIAO. (The older <see cref="AppPaths"/> imports/exports/catalog folders
    /// stay in use until the functions move to this layout.)
    /// </summary>
    public static class TiaoPaths
    {
        public const string RootVariable = "TIAO_ROOT";
        public const string DefaultFolderName = "TIAO";
        public const string HardwareFolderName = "Hardware";
        public const string CatalogFolderName = "Catalog";
        public const string ProgramFolderName = "Program";
        public const string ExportsFolderName = "Exports";
        public const string ProgramBlocksFileName = "ProgramBlocks.db";
        public const string BlocksFolderName = "blocks";
        public const string DbExtension = ".db";
        public const string CatalogFilesSuffix = ".files";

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

        // ------------------------------------------------------------------ folders

        public static string HardwareDir => Path.Combine(Root, HardwareFolderName);
        public static string CatalogDir => Path.Combine(Root, CatalogFolderName);
        public static string ProgramDir => Path.Combine(Root, ProgramFolderName);
        public static string ExportsDir => Path.Combine(Root, ExportsFolderName);

        /// <summary>Creates the root and its four folders. Returns the root.</summary>
        public static string EnsureFolders()
        {
            string root = Root;
            foreach (string folder in new[] { HardwareFolderName, CatalogFolderName, ProgramFolderName, ExportsFolderName })
                Directory.CreateDirectory(Path.Combine(root, folder));
            return root;
        }

        // ------------------------------------------------------------------ per project / catalog

        /// <summary>Hardware\&lt;Project&gt;.db</summary>
        public static string HardwareDb(string projectName) =>
            Path.Combine(HardwareDir, SafeName(projectName) + DbExtension);

        /// <summary>Hardware\&lt;Project&gt;.aml: CAx "golden" export of the source project, used to
        /// recreate GSD devices (no gsdml licence needed) when generating from Hardware\&lt;Project&gt;.db.</summary>
        public static string HardwareGoldenAml(string projectName) =>
            Path.Combine(HardwareDir, SafeName(projectName) + ".aml");

        /// <summary>Catalog\&lt;Catalog&gt;.db</summary>
        public static string CatalogDb(string catalogName) =>
            Path.Combine(CatalogDir, SafeName(catalogName) + DbExtension);

        /// <summary>Catalog\&lt;Catalog&gt;.files (approved extra files next to a catalog source .db).</summary>
        public static string CatalogFilesDir(string catalogName) =>
            Path.Combine(CatalogDir, SafeName(catalogName) + CatalogFilesSuffix);

        /// <summary>Program\&lt;Project&gt;</summary>
        public static string ProgramProjectDir(string projectName) =>
            Path.Combine(ProgramDir, SafeName(projectName));

        /// <summary>Program\&lt;Project&gt;\ProgramBlocks.db</summary>
        public static string ProgramBlocksDb(string projectName) =>
            Path.Combine(ProgramProjectDir(projectName), ProgramBlocksFileName);

        /// <summary>Program\&lt;Project&gt;\blocks (SimaticML files, TIA folder tree kept below it).</summary>
        public static string ProgramBlocksXmlDir(string projectName) =>
            Path.Combine(ProgramProjectDir(projectName), BlocksFolderName);

        /// <summary>Exports\&lt;Project&gt;</summary>
        public static string ExportsProjectDir(string projectName) =>
            Path.Combine(ExportsDir, SafeName(projectName));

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
    }
}
