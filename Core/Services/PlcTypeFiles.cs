using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using TiaOpennessApp.Models.Catalog;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// PLC data type XML files (SimaticML exports of "PLC data types"): read a folder tree (the
    /// sub-folder is the type's group), write one, and read the name and the types a type uses.
    /// Used by the catalog tag templates and by the PlcTypes folder of a hardware CSV set.
    /// </summary>
    public static class PlcTypeFiles
    {
        /// <summary>Folder of the PLC data types inside a hardware CSV folder.</summary>
        public const string FolderName = "PlcTypes";

        /// <summary>All *.xml under <paramref name="folder"/>; the relative folder becomes the group path.</summary>
        public static List<PlcTypeDefinition> ReadFolder(string folder)
        {
            var types = new List<PlcTypeDefinition>();
            if (!Directory.Exists(folder))
                return types;
            string root = Path.GetFullPath(folder).TrimEnd('\\', '/');
            foreach (string file in Directory.GetFiles(root, "*.xml", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string xml = File.ReadAllText(file);
                string? name = NameOf(xml);
                if (name == null)
                    throw new InvalidDataException($"{file} is not a PLC data type export (no SW.Types.PlcStruct name).");
                string relativeDir = Path.GetDirectoryName(file)!.Length > root.Length
                    ? Path.GetDirectoryName(file)!.Substring(root.Length + 1)
                    : string.Empty;
                types.Add(new PlcTypeDefinition { Name = name, GroupPath = relativeDir.Replace('\\', '/'), Xml = xml });
            }
            return types;
        }

        /// <summary>
        /// <see cref="ReadFolder"/> for the catalog: the "types" folder of an --extract-program
        /// (sibling of ProgramBlocks.db) has one sub-folder per PLC (types\&lt;PLC&gt;\&lt;group&gt;); the PLC
        /// name is not part of the group, or generation would create a folder with it.
        /// </summary>
        public static List<PlcTypeDefinition> ReadFolderForCatalog(string folder)
        {
            List<PlcTypeDefinition> types = ReadFolder(folder);
            string full = Path.GetFullPath(folder).TrimEnd('\\', '/');
            if (string.Equals(Path.GetFileName(full), "types", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(Path.GetDirectoryName(full)!, "ProgramBlocks.db")))
            {
                foreach (PlcTypeDefinition type in types)
                {
                    int slash = type.GroupPath.IndexOf('/');
                    type.GroupPath = slash < 0 ? string.Empty : type.GroupPath.Substring(slash + 1);
                }
            }
            return types;
        }

        /// <summary>Writes each type as &lt;folder&gt;\&lt;group&gt;\&lt;name&gt;.xml (characters not allowed in file names become '_').</summary>
        public static void WriteFolder(string folder, IEnumerable<PlcTypeDefinition> types)
        {
            foreach (PlcTypeDefinition type in types)
            {
                string dir = folder;
                foreach (string segment in type.GroupPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                    dir = Path.Combine(dir, SafeFileName(segment));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, SafeFileName(type.Name) + ".xml"), type.Xml, new UTF8Encoding(true));
            }
        }

        /// <summary>Type name from the export (Document/SW.Types.PlcStruct/AttributeList/Name).</summary>
        public static string? NameOf(string xml)
        {
            try
            {
                XElement? plcStruct = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "SW.Types.PlcStruct");
                XElement? name = plcStruct?.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList")?
                    .Elements().FirstOrDefault(e => e.Name.LocalName == "Name");
                string? value = name?.Value.Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        /// <summary>PLC data types used by the members of a type (Datatype="&quot;Name&quot;", also arrays of them).</summary>
        public static List<string> UsedTypes(string xml)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement member in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Member"))
            {
                string datatype = (string?)member.Attribute("Datatype") ?? string.Empty;
                int open = datatype.IndexOf('"');
                int close = open >= 0 ? datatype.IndexOf('"', open + 1) : -1;
                if (open >= 0 && close > open + 1)
                    used.Add(datatype.Substring(open + 1, close - open - 1));
            }
            return used.ToList();
        }

        /// <summary>
        /// The types named in <paramref name="names"/> plus every type they use, in import order (a type
        /// after the types it uses). Missing names are returned in <paramref name="missing"/>.
        /// </summary>
        public static List<PlcTypeDefinition> Closure(IEnumerable<string> names, IReadOnlyList<PlcTypeDefinition> available, out List<string> missing)
        {
            var byName = available.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var ordered = new List<PlcTypeDefinition>();
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missingSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            void Visit(string name, int depth)
            {
                if (done.Contains(name) || depth > 32)
                    return;
                done.Add(name);
                if (!byName.TryGetValue(name, out PlcTypeDefinition? type))
                {
                    missingSet.Add(name);
                    return;
                }
                foreach (string used in UsedTypes(type.Xml))
                    Visit(used, depth + 1);
                ordered.Add(type);
            }

            foreach (string name in names)
                Visit(name, 0);
            missing = missingSet.ToList();
            return ordered;
        }

        private static string SafeFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }
    }
}
