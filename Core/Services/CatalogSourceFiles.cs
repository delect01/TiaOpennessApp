using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TiaOpennessApp.Services
{
    public sealed class CatalogSourceFile
    {
        /// <summary>Path inside the package, '/'-separated (e.g. "templates/Template/Template.ap21").</summary>
        public string Path { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public long Size { get; set; }
        public DateTime ModifiedUtc { get; set; }
    }

    /// <summary>
    /// Approved files of a catalog source (TIA template projects, block library, other documents),
    /// kept in the folder <c>&lt;source&gt;.files\</c> next to the catalog source database and copied
    /// (and signed) into every published package. Categories are the first-level folders.
    /// </summary>
    public static class CatalogSourceFiles
    {
        public static readonly string[] Categories = { "templates", "blocks", "other" };

        /// <summary>catalog-source.db → catalog-source.files</summary>
        public static string FolderFor(string sourceDb) =>
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sourceDb))!, Path.GetFileNameWithoutExtension(sourceDb) + ".files");

        public static List<CatalogSourceFile> List(string sourceDb)
        {
            string root = FolderFor(sourceDb);
            if (!Directory.Exists(root))
                return new List<CatalogSourceFile>();
            string prefix = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            // Block package XML (block-packages\) is managed with its package, not as a loose file.
            string packages = prefix + BlockPackageService.FolderName + Path.DirectorySeparatorChar;
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => !f.StartsWith(packages, StringComparison.OrdinalIgnoreCase))
                .Select(f =>
                {
                    var info = new FileInfo(f);
                    string rel = f.Substring(prefix.Length).Replace('\\', '/');
                    return new CatalogSourceFile
                    {
                        Path = rel,
                        Category = rel.IndexOf('/') >= 0 ? rel.Substring(0, rel.IndexOf('/')) : string.Empty,
                        Size = info.Length,
                        ModifiedUtc = info.LastWriteTimeUtc,
                    };
                })
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Copies files into a category. Returns the package paths; refuses to overwrite.</summary>
        public static List<string> AddFiles(string sourceDb, string category, IEnumerable<string> files)
        {
            string target = CategoryFolder(sourceDb, category);
            var added = new List<string>();
            foreach (string file in files)
            {
                string destination = Path.Combine(target, Path.GetFileName(file));
                if (File.Exists(destination))
                    throw new IOException($"'{category}/{Path.GetFileName(file)}' already exists; remove it first.");
                File.Copy(file, destination);
                added.Add($"{category}/{Path.GetFileName(file)}");
            }
            return added;
        }

        /// <summary>Copies a whole folder (e.g. a TIA template project) into a category, keeping its name.</summary>
        public static int AddFolder(string sourceDb, string category, string folder)
        {
            string source = Path.GetFullPath(folder).TrimEnd('\\', '/');
            string target = Path.Combine(CategoryFolder(sourceDb, category), Path.GetFileName(source));
            if (Directory.Exists(target))
                throw new IOException($"'{category}/{Path.GetFileName(source)}' already exists; remove it first.");

            int count = 0;
            string prefix = source + Path.DirectorySeparatorChar;
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(target, file.Substring(prefix.Length));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
                count++;
            }
            return count;
        }

        /// <summary>Removes a file, or a whole folder when <paramref name="packagePath"/> is a folder.</summary>
        public static void Remove(string sourceDb, string packagePath)
        {
            string root = FolderFor(sourceDb);
            string full = Path.GetFullPath(Path.Combine(root, packagePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"'{packagePath}' is outside the approved files folder.");
            if (File.Exists(full))
                File.Delete(full);
            else if (Directory.Exists(full))
                Directory.Delete(full, true);
        }

        private static string CategoryFolder(string sourceDb, string category)
        {
            if (!Categories.Contains(category, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException($"Unknown category '{category}' (use {string.Join(", ", Categories)}).");
            string folder = Path.Combine(FolderFor(sourceDb), category.ToLowerInvariant());
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
