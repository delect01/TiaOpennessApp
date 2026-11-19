using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>How one program element refers to another (ROADMAP B1).</summary>
    public enum ReferenceKind
    {
        /// <summary>Call of an FB or FC (<c>CallInfo</c>).</summary>
        Call,
        /// <summary>PLC data type used by a member (<c>Datatype="&quot;UDT&quot;"</c>).</summary>
        DataType,
        /// <summary>FB used as the type of a member (multi-instance).</summary>
        MultiInstance,
        /// <summary>FB of an instance DB (<c>InstanceOfName</c>).</summary>
        InstanceOf,
        /// <summary>Instance DB accessed or used as the instance of a call.</summary>
        InstanceDb,
        /// <summary>Global DB accessed.</summary>
        GlobalDb,
        /// <summary>PLC tag of a tag table.</summary>
        Tag,
        /// <summary>User constant of a tag table.</summary>
        Constant,
        /// <summary>System constant (hardware identifier such as <c>MC120~UM1_PD</c>), from the hardware configuration.</summary>
        SystemConstant,
        /// <summary>Instance DB of a system instruction (TON, ESTOP1, ACK_GL…) that is not in the exported program.</summary>
        SystemInstanceDb,
        /// <summary>Name not found in the program (block, type, tag or constant).</summary>
        Missing,
    }

    public sealed class ProgramElement
    {
        public BlockSpec Spec { get; set; } = new BlockSpec();
        public string Device => Spec.Device;
        public string Name => Spec.Name;
        /// <summary>Block, Type or TagTable.</summary>
        public string Kind => string.IsNullOrEmpty(Spec.Kind) ? "Block" : Spec.Kind;
        /// <summary>FB, FC, OB, GlobalDB, InstanceDB, UDT, TagTable…</summary>
        public string BlockType => Spec.BlockType;
        public string Label => Kind == "Block" ? $"{BlockType} {Name}" : Kind == "Type" ? $"UDT {Name}" : $"TagTable {Name}";
        public List<ElementReference> References { get; } = new List<ElementReference>();
        public override string ToString() => Label;
    }

    public sealed class ElementReference
    {
        public ReferenceKind Kind { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Resolved element (block or type); null for tags, constants and missing names.</summary>
        public ProgramElement? Target { get; set; }
        /// <summary>Tag table of a tag or constant; instruction of a system instance DB.</summary>
        public string? TagTable { get; set; }
    }

    /// <summary>Program of one PLC with every element's references resolved.</summary>
    public sealed class ProgramGraph
    {
        public string Device { get; set; } = string.Empty;
        public List<ProgramElement> Elements { get; } = new List<ProgramElement>();
        public Dictionary<string, ProgramElement> Blocks { get; } = new Dictionary<string, ProgramElement>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ProgramElement> Types { get; } = new Dictionary<string, ProgramElement>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ProgramElement> TagTables { get; } = new Dictionary<string, ProgramElement>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Tag name → tag table.</summary>
        public Dictionary<string, string> Tags { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Constant name → tag table.</summary>
        public Dictionary<string, string> Constants { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>XML files that could not be read.</summary>
        public List<string> Unreadable { get; } = new List<string>();

        /// <summary>Block or type by name.</summary>
        public ProgramElement? Find(string name) =>
            Blocks.TryGetValue(name, out ProgramElement? b) ? b : Types.TryGetValue(name, out ProgramElement? t) ? t : null;
    }

    /// <summary>Everything a set of root blocks needs (ROADMAP B1).</summary>
    public sealed class BlockClosure
    {
        public List<ProgramElement> Roots { get; } = new List<ProgramElement>();
        /// <summary>Package members (roots + FB/FC/UDT dependencies + included global DBs and tag tables), in program order.</summary>
        public List<ProgramElement> Members { get; } = new List<ProgramElement>();
        /// <summary>Every tag table whose tags or constants the members use (included or not).</summary>
        public SortedSet<string> UsedTagTables { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Global DBs used by the members and not included: candidates for the package.</summary>
        public List<ProgramElement> GlobalDbs { get; } = new List<ProgramElement>();
        /// <summary>Instance DBs used by the members: each project creates its own (never in the package).</summary>
        public List<ProgramElement> InstanceDbs { get; } = new List<ProgramElement>();
        /// <summary>PLC tags used by the members: tag → tag table.</summary>
        public SortedDictionary<string, string> Tags { get; } = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>User constants used by the members: constant → tag table.</summary>
        public SortedDictionary<string, string> Constants { get; } = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>System constants (hardware identifiers) used by the members: they come from the hardware.</summary>
        public SortedSet<string> SystemConstants { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Instance DBs of system instructions not in the exported program: DB → instruction.</summary>
        public SortedDictionary<string, string> SystemInstanceDbs { get; } = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Names the members use that are not in the program, with the element that uses them.</summary>
        public List<(ProgramElement User, string Name)> Missing { get; } = new List<(ProgramElement, string)>();
    }

    /// <summary>
    /// Dependencies between the blocks, PLC data types and tag tables of a program folder
    /// (<c>ProgramBlocks.db</c> + SimaticML files), read from the XML without TIA Portal.
    /// </summary>
    public static class BlockDependencyService
    {
        private static readonly Regex QuotedName = new Regex("\"([^\"]+)\"", RegexOptions.Compiled);

        /// <summary>PLCs of a program folder.</summary>
        public static List<string> Devices(ProgramDbContent content) =>
            content.Blocks.Select(b => b.Device).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Reads the program of one PLC and resolves every reference.</summary>
        public static ProgramGraph Load(ProgramDbContent content, string device)
        {
            var graph = new ProgramGraph { Device = device };
            foreach (BlockSpec spec in content.Blocks.Where(b => string.Equals(b.Device, device, StringComparison.OrdinalIgnoreCase)))
            {
                var element = new ProgramElement { Spec = spec };
                graph.Elements.Add(element);
                if (element.Kind == "Type")
                    graph.Types[spec.Name] = element;
                else if (element.Kind == "Block")
                    graph.Blocks[spec.Name] = element;
                else if (element.Kind == "TagTable")
                    graph.TagTables[spec.Name] = element;
            }

            var raw = new Dictionary<ProgramElement, List<(ReferenceKind Kind, string Name)>>();
            foreach (ProgramElement element in graph.Elements)
            {
                string file = Path.Combine(content.ProgramDir, element.Spec.SourceFile.Replace('/', Path.DirectorySeparatorChar));
                XDocument xml;
                try
                {
                    xml = XDocument.Load(file);
                }
                catch (Exception ex) when (ex is IOException || ex is XmlException || ex is UnauthorizedAccessException)
                {
                    graph.Unreadable.Add(element.Spec.SourceFile);
                    continue;
                }

                if (element.Kind == "TagTable")
                {
                    ReadTagTable(xml, element.Name, graph);
                    raw[element] = ReadTagTableTypes(xml);
                }
                else
                    raw[element] = ReadReferences(xml);
            }

            foreach (KeyValuePair<ProgramElement, List<(ReferenceKind Kind, string Name)>> pair in raw)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach ((ReferenceKind kind, string name) in pair.Value)
                {
                    ElementReference reference = Resolve(graph, kind, name);
                    if (reference.Target == pair.Key)
                        continue; // e.g. a UDT member list naming its own type
                    if (seen.Add(reference.Kind + "|" + reference.Name))
                        pair.Key.References.Add(reference);
                }
            }
            return graph;
        }

        /// <summary>
        /// Package of <paramref name="rootNames"/>: FB/FC/UDT dependencies are always members,
        /// global DBs only when named in <paramref name="includeGlobalDbs"/> (their own
        /// dependencies are then followed too), tag tables only when named in <paramref name="includeTagTables"/>
        /// (their tags and constants are then no requirements); instance DBs, other tags and constants are requirements.
        /// </summary>
        public static BlockClosure Closure(ProgramGraph graph, IEnumerable<string> rootNames, IEnumerable<string>? includeGlobalDbs = null,
            IEnumerable<string>? includeTagTables = null)
        {
            var closure = new BlockClosure();
            var include = new HashSet<string>(includeGlobalDbs ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var includeTables = new HashSet<string>(includeTagTables ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var members = new HashSet<ProgramElement>();
            var globalDbs = new HashSet<ProgramElement>();
            var instanceDbs = new HashSet<ProgramElement>();
            var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<ProgramElement>();

            foreach (string name in rootNames)
            {
                ProgramElement? root = graph.Find(name);
                if (root == null)
                    throw new ArgumentException($"'{name}' is not a block or PLC data type of PLC {graph.Device}.");
                if (root.BlockType == "InstanceDB")
                    throw new ArgumentException($"'{name}' is an instance DB: choose its FB instead.");
                closure.Roots.Add(root);
                if (members.Add(root))
                    queue.Enqueue(root);
            }

            while (queue.Count > 0)
            {
                ProgramElement element = queue.Dequeue();
                foreach (ElementReference reference in element.References)
                {
                    switch (reference.Kind)
                    {
                        case ReferenceKind.Call:
                        case ReferenceKind.DataType:
                        case ReferenceKind.MultiInstance:
                        case ReferenceKind.InstanceOf:
                            if (reference.Target != null && members.Add(reference.Target))
                                queue.Enqueue(reference.Target);
                            break;
                        case ReferenceKind.GlobalDb:
                            if (include.Contains(reference.Name))
                            {
                                if (members.Add(reference.Target!))
                                    queue.Enqueue(reference.Target!);
                            }
                            else
                            {
                                globalDbs.Add(reference.Target!);
                            }
                            break;
                        case ReferenceKind.InstanceDb:
                            instanceDbs.Add(reference.Target!);
                            // The FB of the instance DB is needed to create it in the project.
                            ElementReference? fb = reference.Target!.References.FirstOrDefault(r => r.Kind == ReferenceKind.InstanceOf);
                            if (fb?.Target != null && members.Add(fb.Target))
                                queue.Enqueue(fb.Target);
                            break;
                        case ReferenceKind.Tag:
                        case ReferenceKind.Constant:
                        {
                            string table = reference.TagTable ?? string.Empty;
                            closure.UsedTagTables.Add(table);
                            if (includeTables.Contains(table) && graph.TagTables.TryGetValue(table, out ProgramElement? tagTable))
                            {
                                if (members.Add(tagTable))
                                    queue.Enqueue(tagTable);
                            }
                            else if (reference.Kind == ReferenceKind.Tag)
                                closure.Tags[reference.Name] = table;
                            else
                                closure.Constants[reference.Name] = table;
                            break;
                        }
                        case ReferenceKind.SystemConstant:
                            closure.SystemConstants.Add(reference.Name);
                            break;
                        case ReferenceKind.SystemInstanceDb:
                            closure.SystemInstanceDbs[reference.Name] = reference.TagTable ?? string.Empty;
                            break;
                        case ReferenceKind.Missing:
                            if (missing.Add(element.Name + "|" + reference.Name))
                                closure.Missing.Add((element, reference.Name));
                            break;
                    }
                }
            }

            foreach (string name in include)
            {
                ProgramElement? db = graph.Find(name);
                if (db == null || db.BlockType != "GlobalDB")
                    throw new ArgumentException($"'{name}' is not a global DB of PLC {graph.Device}.");
                if (!members.Contains(db))
                    throw new ArgumentException($"Global DB '{name}' is not used by the package.");
            }
            foreach (string name in includeTables)
            {
                if (!graph.TagTables.TryGetValue(name, out ProgramElement? table))
                    throw new ArgumentException($"'{name}' is not a tag table of PLC {graph.Device}.");
                if (!members.Contains(table))
                    throw new ArgumentException($"Tag table '{name}' is not used by the package.");
            }

            // Program order = the order generation imports them in.
            closure.Members.AddRange(graph.Elements.Where(members.Contains));
            closure.GlobalDbs.AddRange(graph.Elements.Where(e => globalDbs.Contains(e) && !members.Contains(e)));
            closure.InstanceDbs.AddRange(graph.Elements.Where(instanceDbs.Contains));
            return closure;
        }

        // ------------------------------------------------------------------ XML

        /// <summary>Instance of a system instruction (<c>&lt;Part Name="TON"&gt;&lt;Instance …&gt;</c>): "name\ninstruction".</summary>
        private const char InstructionSeparator = '\n';

        private static List<(ReferenceKind, string)> ReadReferences(XDocument xml)
        {
            var refs = new List<(ReferenceKind, string)>();
            foreach (XElement e in xml.Descendants())
            {
                switch (e.Name.LocalName)
                {
                    case "CallInfo":
                    {
                        string? name = (string?)e.Attribute("Name");
                        if (!string.IsNullOrEmpty(name))
                            refs.Add((ReferenceKind.Call, name!));
                        break;
                    }
                    case "Instance":
                    case "Access":
                    {
                        string? scope = (string?)e.Attribute("Scope");
                        if (scope == "GlobalVariable")
                        {
                            // First component of the symbol: DB or tag name.
                            XElement? component = e.Descendants().FirstOrDefault(c => c.Name.LocalName == "Component");
                            string? name = (string?)component?.Attribute("Name");
                            if (!string.IsNullOrEmpty(name))
                            {
                                // Global instance of a system instruction (TON, ESTOP1…): remember the instruction.
                                string? instruction = e.Name.LocalName == "Instance" && e.Parent?.Name.LocalName == "Part"
                                    ? (string?)e.Parent.Attribute("Name")
                                    : null;
                                refs.Add((ReferenceKind.GlobalDb, instruction == null ? name! : name + InstructionSeparator + instruction));
                            }
                        }
                        else if (scope == "GlobalConstant")
                        {
                            XElement? constant = e.Descendants().FirstOrDefault(c => c.Name.LocalName == "Constant");
                            string? name = (string?)constant?.Attribute("Name");
                            if (!string.IsNullOrEmpty(name))
                                refs.Add((ReferenceKind.Constant, name!));
                        }
                        break;
                    }
                    case "InstanceOfName":
                        if (!string.IsNullOrWhiteSpace(e.Value))
                            refs.Add((ReferenceKind.InstanceOf, e.Value.Trim()));
                        break;
                }

                XAttribute? datatype = e.Attribute("Datatype");
                if (datatype != null && datatype.Value.IndexOf('"') >= 0)
                    foreach (Match m in QuotedName.Matches(datatype.Value))
                        refs.Add((ReferenceKind.DataType, m.Groups[1].Value));
            }
            return refs;
        }

        /// <summary>PLC data types of the tags of a table (<c>&lt;DataTypeName&gt;"UDT"&lt;/DataTypeName&gt;</c>).</summary>
        private static List<(ReferenceKind, string)> ReadTagTableTypes(XDocument xml)
        {
            var refs = new List<(ReferenceKind, string)>();
            foreach (XElement e in xml.Descendants().Where(e => e.Name.LocalName == "DataTypeName"))
                foreach (Match m in QuotedName.Matches(e.Value))
                    refs.Add((ReferenceKind.DataType, m.Groups[1].Value));
            return refs;
        }

        private static void ReadTagTable(XDocument xml, string table, ProgramGraph graph)
        {
            foreach (XElement e in xml.Descendants())
            {
                bool isTag = e.Name.LocalName == "SW.Tags.PlcTag";
                bool isConstant = e.Name.LocalName == "SW.Tags.PlcUserConstant";
                if (!isTag && !isConstant)
                    continue;
                string? name = e.Elements().FirstOrDefault(c => c.Name.LocalName == "AttributeList")
                    ?.Elements().FirstOrDefault(c => c.Name.LocalName == "Name")?.Value;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (isTag)
                    graph.Tags[name!] = table;
                else
                    graph.Constants[name!] = table;
            }
        }

        private static ElementReference Resolve(ProgramGraph graph, ReferenceKind kind, string name)
        {
            string? instruction = null;
            int separator = name.IndexOf(InstructionSeparator);
            if (separator >= 0)
            {
                instruction = name.Substring(separator + 1);
                name = name.Substring(0, separator);
            }
            var reference = new ElementReference { Kind = kind, Name = name };
            switch (kind)
            {
                case ReferenceKind.Call:
                case ReferenceKind.InstanceOf:
                    reference.Target = graph.Blocks.TryGetValue(name, out ProgramElement? block) ? block : null;
                    break;

                case ReferenceKind.DataType:
                    if (graph.Types.TryGetValue(name, out ProgramElement? type))
                    {
                        reference.Target = type;
                    }
                    else if (graph.Blocks.TryGetValue(name, out ProgramElement? fb) && fb.BlockType == "FB")
                    {
                        reference.Kind = ReferenceKind.MultiInstance;
                        reference.Target = fb;
                    }
                    break;

                case ReferenceKind.GlobalDb:
                    if (graph.Blocks.TryGetValue(name, out ProgramElement? db) && (db.BlockType == "GlobalDB" || db.BlockType == "InstanceDB"))
                    {
                        reference.Kind = db.BlockType == "InstanceDB" ? ReferenceKind.InstanceDb : ReferenceKind.GlobalDb;
                        reference.Target = db;
                    }
                    else if (graph.Tags.TryGetValue(name, out string? table))
                    {
                        reference.Kind = ReferenceKind.Tag;
                        reference.TagTable = table;
                    }
                    else if (graph.Constants.TryGetValue(name, out string? constTable))
                    {
                        reference.Kind = ReferenceKind.Constant;
                        reference.TagTable = constTable;
                    }
                    else if (instruction != null)
                    {
                        // System instance DBs (e.g. of F-instructions) are not exported with the program.
                        reference.Kind = ReferenceKind.SystemInstanceDb;
                        reference.TagTable = instruction;
                    }
                    break;

                case ReferenceKind.Constant:
                    if (graph.Constants.TryGetValue(name, out string? cTable))
                    {
                        reference.TagTable = cTable;
                    }
                    else
                    {
                        // Not a user constant: a system constant (hardware identifier, e.g. "MC120~UM1_PD").
                        reference.Kind = ReferenceKind.SystemConstant;
                    }
                    return reference;
            }

            if (reference.Target == null && reference.Kind != ReferenceKind.Tag && reference.Kind != ReferenceKind.Constant &&
                reference.Kind != ReferenceKind.SystemInstanceDb &&
                reference.Kind != ReferenceKind.InstanceOf) // instance DB of a system FB (TON, IEC_TIMER…)
                reference.Kind = ReferenceKind.Missing;
            return reference;
        }
    }
}
