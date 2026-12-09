using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>What adding a package does with one of its members.</summary>
    public enum PackageItemAction
    {
        /// <summary>Not in the program: the XML is copied.</summary>
        Add,
        /// <summary>In the program from an older version of this package (or replaced on request): the XML is overwritten.</summary>
        Update,
        /// <summary>Already in the program with the same XML: nothing to do.</summary>
        Unchanged,
        /// <summary>In the program with the same XML but no origin: only the origin is recorded.</summary>
        Adopt,
        /// <summary>A different block with the same name is in the program: not added.</summary>
        Conflict,
    }

    public sealed class PackageInstallItem
    {
        public BlockPackageMember Member { get; set; } = new BlockPackageMember();
        public PackageItemAction Action { get; set; }
        /// <summary>XML path in the program folder ('/'-separated).</summary>
        public string TargetFile { get; set; } = string.Empty;
        public string GroupPath { get; set; } = string.Empty;
        /// <summary>Block number in the program (null for PLC data types).</summary>
        public int? Number { get; set; }
        /// <summary>True when <see cref="Number"/> differs from the number in the package XML.</summary>
        public bool Renumbered => Number.HasValue && Member.Number.HasValue && Number != Member.Number;
        /// <summary>The block already in the program, if any.</summary>
        public BlockSpec? Existing { get; set; }
        public string Note { get; set; } = string.Empty;
        public string Label => Member.Kind == "Type" ? $"UDT {Member.Name}"
            : Member.Kind == "TagTable" ? $"TagTable {Member.Name}"
            : $"{Member.BlockType} {Member.Name}";
    }

    /// <summary>Result of <see cref="BlockPackageInstallService.Plan"/>: nothing is written until <see cref="BlockPackageInstallService.Apply"/>.</summary>
    public sealed class PackageInstallPlan
    {
        public string ProgramDir { get; set; } = string.Empty;
        /// <summary>False when the project has no ProgramBlocks.db yet (one is created).</summary>
        public bool ProgramExists { get; set; }
        public string Device { get; set; } = string.Empty;
        public BlockPackageDefinition Package { get; set; } = new BlockPackageDefinition();
        /// <summary>Folder of the package XML in the approved catalog.</summary>
        public string PackageFolder { get; set; } = string.Empty;
        public string CatalogVersion { get; set; } = string.Empty;
        public List<PackageInstallItem> Items { get; } = new List<PackageInstallItem>();
        /// <summary>Blocking problems (conflicts, wrong PLC...).</summary>
        public List<string> Errors { get; } = new List<string>();
        /// <summary>Renumbered blocks, blocks left over from an older version...</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>What the program must still provide (global DBs, tags, instance DBs...).</summary>
        public List<string> Requirements { get; } = new List<string>();
        public bool CanApply => Errors.Count == 0;
        public int Changes => Items.Count(i => i.Action != PackageItemAction.Unchanged && i.Action != PackageItemAction.Conflict)
                              + Items.Count(i => i.Action == PackageItemAction.Unchanged && VersionChanges(i));

        internal ProgramDbContent? Content { get; set; }

        internal bool VersionChanges(PackageInstallItem i) =>
            i.Existing != null && string.Equals(i.Existing.PackageId, Package.Id, StringComparison.OrdinalIgnoreCase)
            && i.Existing.PackageVersion != Package.Version;
    }

    /// <summary>
    /// Adds an approved block package to a project's program folder (ROADMAP B3): the package XML is
    /// copied into <c>&lt;P&gt;\Program</c> and recorded in ProgramBlocks.db with its origin (package id,
    /// version, SHA-256 of the approved XML). Generation then imports it like any other block.
    /// Rules (user decisions 2026-11-17):
    /// <list type="bullet">
    /// <item>a block of the same name already in the program is replaced only when it comes from an older
    /// version of the same package (or with <c>replace</c>); with identical XML nothing changes;</item>
    /// <item>a block keeps its number when it is free in the program, otherwise it gets the next free one
    /// (written into the copied XML) and a warning;</item>
    /// <item>instance DBs are not in packages: the plan lists the ones the program still lacks, with the
    /// global DBs, tags and constants the package needs.</item>
    /// </list>
    /// </summary>
    public static class BlockPackageInstallService
    {
        public static PackageInstallPlan Plan(string programDir, ApprovedCatalog catalog, string packageId,
            string? device = null, string? groupPrefix = null, bool replace = false)
        {
            BlockPackageDefinition package = catalog.FindBlockPackage(packageId)
                ?? throw new ArgumentException($"Block package '{packageId}' is not in the approved catalog v{catalog.Version}.");
            var plan = new PackageInstallPlan
            {
                ProgramDir = Path.GetFullPath(programDir),
                Package = package,
                PackageFolder = catalog.BlockPackageFolder(package.Id),
                CatalogVersion = catalog.Version,
            };

            foreach (string problem in BlockPackageService.CheckFiles(catalog.PackageDir, package))
                plan.Errors.Add("Approved catalog: " + problem);

            ProgramDbContent? content = null;
            if (File.Exists(ProgramDbService.DbPathOf(plan.ProgramDir)))
            {
                content = ProgramDbService.Read(plan.ProgramDir);
                plan.ProgramExists = true;
                ProgramCheck check = ProgramDbService.Check(content);
                foreach (string missing in check.Missing)
                    plan.Errors.Add($"Program XML missing: {missing}");
                if (check.Changed.Count > 0)
                    plan.Warnings.Add($"{check.Changed.Count} XML file(s) of the program changed since extraction (kept as they are).");
            }
            plan.Content = content;

            // PLC: given, or the only one of the program.
            List<string> devices = content == null ? new List<string>()
                : content.Blocks.Select(b => b.Device).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!string.IsNullOrWhiteSpace(device))
            {
                plan.Device = devices.FirstOrDefault(d => string.Equals(d, device!.Trim(), StringComparison.OrdinalIgnoreCase)) ?? device!.Trim();
                if (devices.Count > 0 && !devices.Contains(plan.Device, StringComparer.OrdinalIgnoreCase))
                    plan.Warnings.Add($"PLC '{plan.Device}' has no blocks in the program yet (PLCs: {string.Join(", ", devices)}).");
            }
            else if (devices.Count == 1)
                plan.Device = devices[0];
            else
            {
                plan.Errors.Add(devices.Count == 0
                    ? "The project has no program yet: give the PLC name (a new program is created)."
                    : $"The program has several PLCs ({string.Join(", ", devices)}): choose one.");
                return plan;
            }
            if (plan.Device.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                plan.Errors.Add($"'{plan.Device}' is not a valid PLC name.");
                return plan;
            }

            string prefix = NormalizeGroup(groupPrefix);
            List<BlockSpec> existing = content?.Blocks.Where(b => string.Equals(b.Device, plan.Device, StringComparison.OrdinalIgnoreCase)).ToList()
                ?? new List<BlockSpec>();
            var byKey = new Dictionary<string, (BlockSpec Spec, string? Hash)>();
            if (content != null)
                for (int i = 0; i < content.Blocks.Count; i++)
                    if (string.Equals(content.Blocks[i].Device, plan.Device, StringComparison.OrdinalIgnoreCase))
                        byKey[Key(content.Blocks[i].Kind, content.Blocks[i].Name)] = (content.Blocks[i], content.Hashes[i]);

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (BlockPackageMember m in package.Members)
            {
                var item = new PackageInstallItem { Member = m };
                plan.Items.Add(item);
                if (byKey.TryGetValue(Key(m.Kind, m.Name), out var found))
                {
                    item.Existing = found.Spec;
                    item.TargetFile = found.Spec.SourceFile;
                    item.GroupPath = found.Spec.GroupPath;
                    item.Number = found.Spec.Number ?? m.Number;
                    bool samePackage = string.Equals(found.Spec.PackageId, package.Id, StringComparison.OrdinalIgnoreCase);
                    SimaticMlCompare.Result same = CompareWithProgram(plan, found.Spec, found.Hash, m);
                    if (same == SimaticMlCompare.Result.Same)
                    {
                        if (samePackage)
                            item.Action = PackageItemAction.Unchanged;
                        else if (string.IsNullOrEmpty(found.Spec.PackageId))
                        {
                            item.Action = PackageItemAction.Adopt;
                            item.Note = "same XML already in the program: origin recorded";
                        }
                        else
                        {
                            item.Action = PackageItemAction.Unchanged;
                            item.Note = $"same XML, already from package {found.Spec.PackageId}";
                        }
                    }
                    else if (samePackage)
                    {
                        item.Action = PackageItemAction.Update;
                        item.Note = $"v{found.Spec.PackageVersion} → v{package.Version}" +
                                    (same == SimaticMlCompare.Result.TextsDiffer ? ", only titles/comments change" : string.Empty);
                    }
                    else if (same == SimaticMlCompare.Result.TextsDiffer)
                    {
                        // Same code, e.g. the program's project lacks the translations: take the approved texts.
                        item.Action = PackageItemAction.Update;
                        item.Note = "same code, titles/comments taken from the package";
                    }
                    else if (replace)
                    {
                        item.Action = PackageItemAction.Update;
                        item.Note = string.IsNullOrEmpty(found.Spec.PackageId) ? "replaces the program's block" : $"replaces the block of package {found.Spec.PackageId}";
                        plan.Warnings.Add($"{item.Label}: {item.Note}.");
                    }
                    else
                    {
                        item.Action = PackageItemAction.Conflict;
                        item.Note = string.IsNullOrEmpty(found.Spec.PackageId)
                            ? "a different block with this name is in the program"
                            : $"a different version comes from package {found.Spec.PackageId} v{found.Spec.PackageVersion}";
                        plan.Errors.Add($"{item.Label}: {item.Note} (use replace to overwrite it).");
                    }
                }
                else
                {
                    item.Action = PackageItemAction.Add;
                    item.GroupPath = JoinGroup(prefix, m.GroupPath);
                    item.TargetFile = TargetFile(m, plan.Device, prefix);
                    item.Number = m.Number;
                }
            }

            foreach (BlockSpec b in existing)
                if (b.Number.HasValue && NumberKind(b.BlockType) is string k)
                    used.Add(k + b.Number.Value);
            // Blocks that stay in place keep their numbers; new ones take the original number when free.
            foreach (PackageInstallItem item in plan.Items.Where(i => i.Action == PackageItemAction.Add && i.Number.HasValue))
            {
                string? kind = NumberKind(item.Member.BlockType);
                if (kind == null)
                {
                    item.Number = null;
                    continue;
                }
                int original = item.Number!.Value;
                int n = original;
                while (used.Contains(kind + n))
                    n++;
                used.Add(kind + n);
                item.Number = n;
                if (n != original)
                {
                    BlockSpec? holder = existing.FirstOrDefault(b => NumberKind(b.BlockType) == kind && b.Number == original);
                    plan.Warnings.Add($"{item.Label}: {kind}{original} is used by {holder?.Name ?? "another block"}; it becomes {kind}{n}.");
                }
            }

            // Files the new blocks would overwrite.
            var existingFiles = new HashSet<string>(existing.Select(b => b.SourceFile), StringComparer.OrdinalIgnoreCase);
            if (content != null)
                foreach (BlockSpec b in content.Blocks)
                    existingFiles.Add(b.SourceFile);
            foreach (PackageInstallItem item in plan.Items.Where(i => i.Action == PackageItemAction.Add && existingFiles.Contains(i.TargetFile)))
                plan.Errors.Add($"{item.Label}: {item.TargetFile} already exists in the program.");

            foreach (BlockSpec b in existing.Where(b => string.Equals(b.PackageId, package.Id, StringComparison.OrdinalIgnoreCase)
                                                     && !package.Members.Any(m => Key(m.Kind, m.Name) == Key(b.Kind, b.Name))))
                plan.Warnings.Add($"{b.Name} came from v{b.PackageVersion} of the package and is not in v{package.Version}: it stays in the program.");

            CheckRequirements(plan, content, existing);
            return plan;
        }

        /// <summary>
        /// Writes the plan: the program folder is rebuilt next to the current one with the package XML and
        /// swapped in (previous folder kept as Program.bak). Returns the program summary.
        /// </summary>
        public static ProgramDbSummary Apply(PackageInstallPlan plan)
        {
            if (!plan.CanApply)
                throw new InvalidOperationException("The package cannot be added: " + string.Join("; ", plan.Errors));
            ProgramDbContent? content = plan.Content;
            string? source = null;
            content?.Info.TryGetValue(ProgramDbService.InfoKeys.Source, out source);
            string? projectName = null;
            content?.Info.TryGetValue(ProgramDbService.InfoKeys.ProjectName, out projectName);
            BlockPackageDefinition package = plan.Package;

            return ProgramDbService.ReplaceProgramDir(plan.ProgramDir, building =>
            {
                if (content != null)
                    foreach (string folder in ProgramDbService.XmlFolders)
                        ProgramDbService.CopyDirectory(Path.Combine(plan.ProgramDir, folder), Path.Combine(building, folder));

                var blocks = content?.Blocks.ToList() ?? new List<BlockSpec>();
                foreach (PackageInstallItem item in plan.Items)
                {
                    BlockPackageMember m = item.Member;
                    switch (item.Action)
                    {
                        case PackageItemAction.Add:
                        case PackageItemAction.Update:
                            CopyMember(plan, item, building);
                            BlockSpec spec = item.Existing ?? new BlockSpec();
                            if (item.Existing == null)
                                blocks.Add(spec);
                            spec.Device = plan.Device;
                            spec.GroupPath = item.GroupPath;
                            spec.Kind = string.IsNullOrEmpty(m.Kind) ? "Block" : m.Kind;
                            spec.Name = m.Name;
                            spec.Number = item.Number;
                            spec.AutoNumber = item.Number.HasValue ? false : m.AutoNumber;
                            spec.BlockType = m.BlockType;
                            spec.ProgrammingLanguage = m.ProgrammingLanguage;
                            spec.MemoryLayout = m.MemoryLayout;
                            spec.Title = m.Title;
                            spec.Comment = m.Comment;
                            spec.SourceFile = item.TargetFile;
                            SetOrigin(spec, package, m);
                            break;
                        case PackageItemAction.Adopt:
                            SetOrigin(item.Existing!, package, m);
                            break;
                        case PackageItemAction.Unchanged:
                            if (plan.VersionChanges(item))
                                SetOrigin(item.Existing!, package, m);
                            break;
                    }
                }
                return blocks;
            }, source: source ?? $"block package {package.Id}", projectName: string.IsNullOrEmpty(projectName) ? null : projectName);
        }

        /// <summary>The plan as text lines (CLI output and TIAO preview).</summary>
        public static List<string> Describe(PackageInstallPlan plan)
        {
            var lines = new List<string>();
            foreach (PackageInstallItem item in plan.Items)
                lines.Add($"  {item.Action,-9} {item.Label,-36} " +
                          (item.Number.HasValue ? $"no. {item.Number,-5} " : "          ") +
                          $"{item.TargetFile}{(item.Note.Length > 0 ? "  (" + item.Note + ")" : string.Empty)}");
            foreach (string warning in plan.Warnings)
                lines.Add($"  WARN  {warning}");
            foreach (string requirement in plan.Requirements)
                lines.Add($"  NEEDS {requirement}");
            foreach (string error in plan.Errors)
                lines.Add($"  ERROR {error}");
            return lines;
        }

        // ------------------------------------------------------------------ helpers

        private static void CopyMember(PackageInstallPlan plan, PackageInstallItem item, string building)
        {
            string from = Path.Combine(plan.PackageFolder, item.Member.File.Replace('/', Path.DirectorySeparatorChar));
            string to = Path.Combine(building, item.TargetFile.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
            if (!string.Equals(ProgramDbService.Sha256(to), item.Member.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{item.Member.File} of package {plan.Package.Id} does not match the approved catalog.");
            if (item.Renumbered)
                SetXmlNumber(to, item.Number!.Value);
        }

        /// <summary>Program's XML against the package XML (export time and block number ignored).</summary>
        private static SimaticMlCompare.Result CompareWithProgram(PackageInstallPlan plan, BlockSpec existing, string? existingHash,
            BlockPackageMember m)
        {
            if (string.Equals(existingHash, m.Sha256, StringComparison.OrdinalIgnoreCase))
                return SimaticMlCompare.Result.Same;
            string programFile = Path.Combine(plan.ProgramDir, existing.SourceFile.Replace('/', Path.DirectorySeparatorChar));
            string packageFile = Path.Combine(plan.PackageFolder, m.File.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(programFile) || !File.Exists(packageFile))
                return SimaticMlCompare.Result.Different;
            try
            {
                return SimaticMlCompare.Compare(programFile, packageFile);
            }
            catch (XmlException)
            {
                return SimaticMlCompare.Result.Different;
            }
        }

        private static void SetOrigin(BlockSpec spec, BlockPackageDefinition package, BlockPackageMember m)
        {
            spec.PackageId = package.Id;
            spec.PackageVersion = package.Version;
            spec.PackageSha256 = m.Sha256;
        }

        private static void CheckRequirements(PackageInstallPlan plan, ProgramDbContent? content, List<BlockSpec> existing)
        {
            BlockPackageRequirements req = plan.Package.Requirements;
            var names = new HashSet<string>(existing.Select(b => b.Name), StringComparer.OrdinalIgnoreCase);
            foreach (BlockPackageMember m in plan.Package.Members)
                names.Add(m.Name);

            foreach (string db in req.GlobalDbs.Where(d => !names.Contains(d)))
                plan.Requirements.Add($"Global DB {db} is not in the program.");
            foreach (BlockPackageInstanceDb db in req.InstanceDbs.Where(d => !names.Contains(d.Name)))
                plan.Requirements.Add($"Instance DB {db.Name} of {db.Of} is not in the program: generation creates it.");

            List<PackageInstallItem> newTables = plan.Items.Where(i => i.Action == PackageItemAction.Add && i.Member.Kind == "TagTable").ToList();
            if (req.Tags.Count > 0 || req.Constants.Count > 0 || newTables.Count > 0)
            {
                ProgramGraph? graph = null;
                if (content != null && existing.Count > 0)
                {
                    try { graph = BlockDependencyService.Load(content, plan.Device); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException) { graph = null; }
                }
                // A tag of a new table that another table of the program already has: TIA refuses the import.
                if (graph != null)
                    foreach (PackageInstallItem table in newTables)
                    {
                        string file = Path.Combine(plan.PackageFolder, table.Member.File.Replace('/', Path.DirectorySeparatorChar));
                        List<string> clashes = TagNames(file)
                            .Where(t => graph.Tags.ContainsKey(t) || graph.Constants.ContainsKey(t))
                            .Select(t => $"{t} ({(graph.Tags.TryGetValue(t, out string? tt) ? tt : graph.Constants[t])})")
                            .ToList();
                        if (clashes.Count > 0)
                            plan.Warnings.Add($"{table.Label}: {clashes.Count} tag(s) already in other tables of the program, " +
                                              $"TIA will refuse them: {string.Join(", ", clashes.Take(8))}{(clashes.Count > 8 ? ", …" : string.Empty)}.");
                    }
                foreach (BlockPackageTag tag in req.Tags.Where(t => graph == null || !graph.Tags.ContainsKey(t.Name)))
                    plan.Requirements.Add($"PLC tag {tag.Name} (table {tag.Table} in the source) is not in the program.");
                foreach (BlockPackageTag c in req.Constants.Where(t => graph == null || !graph.Constants.ContainsKey(t.Name)))
                    plan.Requirements.Add($"Constant {c.Name} (table {c.Table} in the source) is not in the program.");
            }
            if (req.SystemConstants.Count > 0)
                plan.Requirements.Add($"Hardware identifiers used (from the hardware configuration): {string.Join(", ", req.SystemConstants)}.");
        }

        /// <summary>Names of the tags and user constants of a tag table XML (none if it cannot be read).</summary>
        private static List<string> TagNames(string file)
        {
            try
            {
                return XDocument.Load(file).Descendants()
                    .Where(e => e.Name.LocalName == "SW.Tags.PlcTag" || e.Name.LocalName == "SW.Tags.PlcUserConstant")
                    .Select(e => e.Elements().FirstOrDefault(c => c.Name.LocalName == "AttributeList")
                        ?.Elements().FirstOrDefault(c => c.Name.LocalName == "Name")?.Value)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Select(n => n!)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is XmlException || ex is UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }

        /// <summary>blocks/&lt;srcPLC&gt;/rest → blocks/&lt;PLC&gt;/[prefix/]rest.</summary>
        internal static string TargetFile(BlockPackageMember m, string device, string prefix)
        {
            string[] parts = m.File.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            string folder = parts.Length > 2 ? parts[0] : (m.Kind == "Type" ? "types" : m.Kind == "TagTable" ? "tags" : "blocks");
            IEnumerable<string> rest = parts.Length > 2 ? parts.Skip(2) : parts.Skip(parts.Length - 1);
            var all = new List<string> { folder, device };
            if (prefix.Length > 0)
                all.AddRange(prefix.Split('/'));
            all.AddRange(rest);
            return string.Join("/", all);
        }

        private static string NormalizeGroup(string? group)
        {
            if (string.IsNullOrWhiteSpace(group))
                return string.Empty;
            string[] parts = group!.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            foreach (string p in parts)
                if (p == "." || p == ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new ArgumentException($"'{group}' is not a valid group folder.");
            return string.Join("/", parts);
        }

        private static string JoinGroup(string prefix, string group) =>
            prefix.Length == 0 ? group ?? string.Empty
            : string.IsNullOrEmpty(group) ? prefix : prefix + "/" + group;

        private static string Key(string? kind, string name) =>
            $"{(string.IsNullOrEmpty(kind) ? "Block" : kind)}|{name}".ToUpperInvariant();

        /// <summary>Number space of a block type (DB, FB, FC, OB); null when it has no number.</summary>
        internal static string? NumberKind(string? blockType)
        {
            string t = (blockType ?? string.Empty).Trim().ToUpperInvariant();
            if (t.EndsWith("DB", StringComparison.Ordinal)) return "DB";
            if (t == "FB" || t == "FC" || t == "OB") return t;
            return null;
        }

        /// <summary>Changes the block number in a SimaticML file (SW.Blocks.*/AttributeList/Number), keeping the encoding.</summary>
        internal static void SetXmlNumber(string path, int number)
        {
            byte[] bytes = File.ReadAllBytes(path);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            XDocument doc;
            using (var stream = new MemoryStream(bytes))
                doc = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            XElement? numberElement = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.Ordinal))?
                .Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList")?
                .Elements().FirstOrDefault(e => e.Name.LocalName == "Number");
            if (numberElement == null)
                throw new InvalidDataException($"{path}: no block number to change.");
            numberElement.Value = number.ToString(System.Globalization.CultureInfo.InvariantCulture);

            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(bom), OmitXmlDeclaration = doc.Declaration == null };
            using (var stream = File.Create(path))
            using (XmlWriter writer = XmlWriter.Create(stream, settings))
                doc.Save(writer);
        }
    }
}
