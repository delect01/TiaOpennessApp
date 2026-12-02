using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Catalog;

namespace TiaOpennessApp.Services
{
    /// <summary>Result of building a package from a program: the definition plus notes for the administrator.</summary>
    public sealed class BlockPackageDraft
    {
        public BlockPackageDefinition Package { get; set; } = new BlockPackageDefinition();
        public BlockClosure Closure { get; set; } = new BlockClosure();
        /// <summary>Program folder the XML files are copied from.</summary>
        public string ProgramDir { get; set; } = string.Empty;
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// Block packages of the approved catalog (ROADMAP B2). A package is built from a project's
    /// program folder (<see cref="BlockDependencyService"/>), its XML files live in
    /// <c>&lt;files root&gt;\block-packages\&lt;Id&gt;\</c> (the catalog source's <c>.files</c> folder, or the
    /// published package, where the manifest signs them) and its definition in <c>block_packages</c>.
    /// </summary>
    public static class BlockPackageService
    {
        public const string FolderName = "block-packages";

        /// <summary>Folder of one package below a files root (catalog source .files or published package).</summary>
        public static string PackageFolder(string filesRoot, string packageId) =>
            Path.Combine(filesRoot, FolderName, packageId);

        public static bool IsValidId(string id) =>
            !string.IsNullOrWhiteSpace(id) && id.Length <= 64 && id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.');

        /// <summary>Builds the package of <paramref name="roots"/> (no files written).</summary>
        public static BlockPackageDraft FromProgram(ProgramDbContent content, string device, IReadOnlyList<string> roots,
            IReadOnlyList<string> includeGlobalDbs, string id, string name, string version, string description,
            IReadOnlyList<string>? includeTagTables = null)
        {
            if (!IsValidId(id))
                throw new ArgumentException($"Package id '{id}' is not valid (letters, digits, '_', '-', '.'; at most 64).");
            if (roots.Count == 0)
                throw new ArgumentException("Choose at least one root block.");

            ProgramGraph graph = BlockDependencyService.Load(content, device);
            BlockClosure closure = BlockDependencyService.Closure(graph, roots, includeGlobalDbs, includeTagTables);
            var draft = new BlockPackageDraft { Closure = closure, ProgramDir = content.ProgramDir };
            BlockPackageDefinition package = draft.Package;
            package.Id = id.Trim();
            package.Name = string.IsNullOrWhiteSpace(name) ? package.Id : name.Trim();
            package.Version = string.IsNullOrWhiteSpace(version) ? "1.0" : version.Trim();
            package.Description = description?.Trim() ?? string.Empty;
            package.SourceProgram = content.ProgramDir;
            package.SourcePlc = graph.Device;
            package.CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            package.Roots = closure.Roots.Select(r => r.Name).ToList();

            foreach (ProgramElement m in closure.Members)
            {
                if (m.BlockType == "OB")
                    draft.Warnings.Add($"{m.Label} is an organization block: it is imported as is and may clash with the project's OBs.");
                if (m.Kind == "TagTable")
                {
                    int tags = graph.Tags.Count(t => string.Equals(t.Value, m.Name, StringComparison.OrdinalIgnoreCase));
                    draft.Warnings.Add($"Tag table '{m.Name}' is included whole ({tags} tag(s)): its addresses must be free in the projects that use the package.");
                }
                string file = Path.Combine(content.ProgramDir, m.Spec.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file))
                    throw new FileNotFoundException($"XML of {m.Label} not found: {file}", file);
                package.Members.Add(new BlockPackageMember
                {
                    Kind = m.Kind,
                    BlockType = m.BlockType,
                    Name = m.Name,
                    GroupPath = m.Spec.GroupPath ?? string.Empty,
                    Number = m.Spec.Number,
                    AutoNumber = m.Spec.AutoNumber,
                    ProgrammingLanguage = m.Spec.ProgrammingLanguage ?? string.Empty,
                    MemoryLayout = m.Spec.MemoryLayout ?? string.Empty,
                    Title = m.Spec.Title ?? string.Empty,
                    Comment = m.Spec.Comment ?? string.Empty,
                    File = m.Spec.SourceFile.Replace('\\', '/'),
                    Sha256 = ProgramDbService.Sha256(file),
                    Role = closure.Roots.Contains(m) ? BlockPackageRoles.Root
                         : m.BlockType == "GlobalDB" ? BlockPackageRoles.GlobalDb
                         : m.Kind == "TagTable" ? BlockPackageRoles.TagTable
                         : BlockPackageRoles.Dependency,
                });
            }

            BlockPackageRequirements req = package.Requirements;
            req.GlobalDbs = closure.GlobalDbs.Select(d => d.Name).ToList();
            req.InstanceDbs = closure.InstanceDbs.Select(d => new BlockPackageInstanceDb
            {
                Name = d.Name,
                Of = d.References.FirstOrDefault(r => r.Kind == ReferenceKind.InstanceOf)?.Name ?? string.Empty,
            }).ToList();
            req.Tags = closure.Tags.Select(t => new BlockPackageTag { Name = t.Key, Table = t.Value }).ToList();
            req.Constants = closure.Constants.Select(t => new BlockPackageTag { Name = t.Key, Table = t.Value }).ToList();
            req.SystemConstants = closure.SystemConstants.ToList();
            req.SystemInstanceDbs = closure.SystemInstanceDbs.Select(p => new BlockPackageInstanceDb { Name = p.Key, Of = p.Value }).ToList();

            foreach ((ProgramElement user, string missing) in closure.Missing)
                draft.Warnings.Add($"{user.Name} uses '{missing}', which is not in the program.");
            foreach (string file in graph.Unreadable)
                draft.Warnings.Add($"Unreadable XML: {file}");
            return draft;
        }

        /// <summary>
        /// Writes the package into a catalog source: XML files to <c>&lt;source&gt;.files\block-packages\&lt;Id&gt;</c>
        /// (built next to it and swapped in, so a failure leaves the previous version) and the definition row.
        /// </summary>
        public static void Save(string sourceDb, BlockPackageDraft draft)
        {
            BlockPackageDefinition package = draft.Package;
            string target = PackageFolder(CatalogSourceFiles.FolderFor(sourceDb), package.Id);
            string building = target + ".new";
            string backup = target + ".old";
            if (Directory.Exists(building))
                Directory.Delete(building, true);
            Directory.CreateDirectory(building);
            try
            {
                foreach (BlockPackageMember m in package.Members)
                {
                    string from = Path.Combine(draft.ProgramDir, m.File.Replace('/', Path.DirectorySeparatorChar));
                    string to = Path.Combine(building, m.File.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(from, to);
                    if (!string.Equals(ProgramDbService.Sha256(to), m.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"{m.File} changed while the package was being saved; try again.");
                }

                if (Directory.Exists(backup))
                    Directory.Delete(backup, true);
                if (Directory.Exists(target))
                    Directory.Move(target, backup);
                Directory.Move(building, target);
            }
            catch
            {
                try { Directory.Delete(building, true); } catch { /* best effort */ }
                if (!Directory.Exists(target) && Directory.Exists(backup))
                    Directory.Move(backup, target);
                throw;
            }

            try
            {
                using (SqliteConnection db = CatalogDatabase.Open(sourceDb))
                    CatalogDatabase.SaveBlockPackage(db, package);
            }
            catch
            {
                // Keep files and database consistent: put the previous files back.
                try
                {
                    Directory.Delete(target, true);
                    if (Directory.Exists(backup))
                        Directory.Move(backup, target);
                }
                catch { /* best effort */ }
                throw;
            }
            try { if (Directory.Exists(backup)) Directory.Delete(backup, true); } catch { /* best effort */ }
        }

        /// <summary>Removes a package (row and files) from a catalog source.</summary>
        public static bool Delete(string sourceDb, string packageId)
        {
            bool removed;
            using (SqliteConnection db = CatalogDatabase.Open(sourceDb))
                removed = CatalogDatabase.DeleteBlockPackage(db, packageId);
            string folder = PackageFolder(CatalogSourceFiles.FolderFor(sourceDb), packageId);
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
            return removed;
        }

        /// <summary>
        /// Checks that every member's XML is in <paramref name="filesRoot"/> with the recorded SHA-256
        /// (and that no other XML is there). Returns the problems found.
        /// </summary>
        public static List<string> CheckFiles(string filesRoot, BlockPackageDefinition package)
        {
            var problems = new List<string>();
            string folder = PackageFolder(filesRoot, package.Id);
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BlockPackageMember m in package.Members)
            {
                string file = Path.Combine(folder, m.File.Replace('/', Path.DirectorySeparatorChar));
                expected.Add(Path.GetFullPath(file));
                if (!File.Exists(file))
                    problems.Add($"{package.Id}: missing {m.File}");
                else if (!string.Equals(ProgramDbService.Sha256(file), m.Sha256, StringComparison.OrdinalIgnoreCase))
                    problems.Add($"{package.Id}: {m.File} was changed");
            }
            if (Directory.Exists(folder))
                foreach (string extra in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                             .Where(f => !expected.Contains(Path.GetFullPath(f))))
                    problems.Add($"{package.Id}: unexpected file {extra.Substring(folder.Length).TrimStart('\\', '/')}");
            return problems;
        }

        /// <summary>Default version for a new version of an existing package: "1.0" → "1.1", "2" → "3".</summary>
        public static string NextVersion(string? current)
        {
            if (string.IsNullOrWhiteSpace(current))
                return "1.0";
            string[] parts = current!.Trim().Split('.');
            if (int.TryParse(parts[parts.Length - 1], NumberStyles.None, CultureInfo.InvariantCulture, out int last))
            {
                parts[parts.Length - 1] = (last + 1).ToString(CultureInfo.InvariantCulture);
                return string.Join(".", parts);
            }
            return current + ".1";
        }
    }
}
