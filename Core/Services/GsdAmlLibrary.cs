using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>One GSD device of the catalog's GSD AML.</summary>
    public sealed class GsdAmlDevice
    {
        public string Name { get; set; } = string.Empty;
        /// <summary>Name in the source project.</summary>
        public string SourceName { get; set; } = string.Empty;
        /// <summary>Head (DAP) type identifier, e.g. "GSD:GSDML-...XML/DAP/UHX25 V5.0".</summary>
        public string Identifier { get; set; } = string.Empty;

        /// <summary>Modules plugged in the library device (position order); copies keep them as they are.</summary>
        public List<GsdAmlModule> Modules { get; set; } = new List<GsdAmlModule>();
    }

    public sealed class GsdAmlModule
    {
        public string Name { get; set; } = string.Empty;
        public int Position { get; set; }
        public string Identifier { get; set; } = string.Empty;

        /// <summary>Names of its submodules (e.g. "DIO 1024").</summary>
        public List<string> SubModules { get; set; } = new List<string>();
    }

    /// <summary>
    /// GSD devices of the approved catalog: an AML (<see cref="RelativePath"/> in the catalog files) with only
    /// the GSD devices of a CAx export, renamed so they never clash with a project's devices. Generation uses it
    /// when a project has no golden AML of its own: every GSD device of the project is a copy, by type, of one of
    /// these (<see cref="GoldenAmlCloner"/>), and the library devices are deleted after the import.
    /// </summary>
    public static class GsdAmlLibrary
    {
        /// <summary>Path inside the catalog files / published package.</summary>
        public const string RelativePath = "gsd/gsd-devices.aml";
        public const string NamePrefix = "GSDLIB_";

        private const string RolePrefix = "AutomationProjectConfigurationRoleClassLib/";

        /// <summary>The GSD AML of a catalog source (<c>&lt;source&gt;.files\gsd\gsd-devices.aml</c>).</summary>
        public static string SourcePath(string sourceDb) =>
            Path.Combine(CatalogSourceFiles.FolderFor(sourceDb), RelativePath.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>The GSD AML of a published package, or null when the catalog has none.</summary>
        public static string? PackagePath(string packageDir)
        {
            string path = Path.Combine(packageDir, RelativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Writes <paramref name="outAml"/> = the GSD devices of <paramref name="inAml"/> (a CAx export of a TIA
        /// project): other devices, subnets and links removed, GSD devices renamed with <see cref="NamePrefix"/>.
        /// </summary>
        public static List<GsdAmlDevice> Build(string inAml, string outAml)
        {
            XDocument doc = XDocument.Load(inAml);
            List<XElement> devices = ElementsWithRole(doc, "Device").ToList();
            if (devices.Count == 0)
                throw new InvalidDataException($"{inAml} is not a CAx export of a TIA project (no devices).");

            var result = new List<GsdAmlDevice>();
            foreach (XElement device in devices)
            {
                string? identifier = HeadIdentifier(device);
                if (identifier == null)
                {
                    device.Remove();
                    continue;
                }
                string sourceName = (string?)device.Attribute("Name") ?? string.Empty;
                string name = sourceName.StartsWith(NamePrefix, StringComparison.Ordinal) ? sourceName : NamePrefix + sourceName;
                device.SetAttributeValue("Name", name);
                // The head module carries the device name of GSD devices.
                foreach (XElement head in device.Descendants("InternalElement").Where(e =>
                             string.Equals((string?)e.Attribute("Name"), sourceName, StringComparison.OrdinalIgnoreCase)))
                    head.SetAttributeValue("Name", name);
                result.Add(new GsdAmlDevice { Name = name, SourceName = sourceName, Identifier = identifier });
            }
            if (result.Count == 0)
                throw new InvalidDataException($"{inAml} has no GSD devices.");

            // Subnets, IO systems (inside the removed PLCs) and every link: generation connects the copies.
            foreach (XElement subnet in ElementsWithRole(doc, "Subnet").ToList())
                subnet.Remove();
            foreach (XElement link in doc.Descendants("InternalLink").ToList())
                link.Remove();

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outAml))!);
            string temp = outAml + ".tmp";
            doc.Save(temp);
            if (File.Exists(outAml))
                File.Delete(outAml);
            File.Move(temp, outAml);
            return result;
        }

        /// <summary>GSD devices of an AML (catalog GSD AML or any CAx export).</summary>
        public static List<GsdAmlDevice> Read(string aml)
        {
            XDocument doc = XDocument.Load(aml);
            return ElementsWithRole(doc, "Device")
                .Select(d => (Device: d, Identifier: HeadIdentifier(d)))
                .Where(d => d.Identifier != null)
                .Select(d =>
                {
                    string name = (string?)d.Device.Attribute("Name") ?? string.Empty;
                    return new GsdAmlDevice
                    {
                        Name = name,
                        SourceName = name.StartsWith(NamePrefix, StringComparison.Ordinal) ? name.Substring(NamePrefix.Length) : name,
                        Identifier = d.Identifier!,
                        Modules = ModulesOf(d.Device),
                    };
                })
                .ToList();
        }

        /// <summary>GSD modules ("/M/" type identifier) of a device, with their submodule names.</summary>
        private static List<GsdAmlModule> ModulesOf(XElement device)
        {
            string? Attr(XElement e, string name) => e.Elements("Attribute")
                .FirstOrDefault(a => (string?)a.Attribute("Name") == name)?.Element("Value")?.Value;
            return device.Descendants("InternalElement")
                .Select(e => (Element: e, Id: Attr(e, "TypeIdentifier") ?? string.Empty))
                .Where(m => m.Id.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase) && m.Id.IndexOf("/M/", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(m => new GsdAmlModule
                {
                    Name = (string?)m.Element.Attribute("Name") ?? string.Empty,
                    Position = int.TryParse(Attr(m.Element, "PositionNumber"), out int p) ? p : 0,
                    Identifier = m.Id,
                    SubModules = m.Element.Elements("InternalElement").Select(s => (string?)s.Attribute("Name") ?? string.Empty).ToList(),
                })
                .OrderBy(m => m.Position)
                .ToList();
        }

        /// <summary>The GSD file part of a type identifier ("GSD:GSDML-...XML").</summary>
        public static string GsdFile(string identifier)
        {
            int xml = identifier.IndexOf(".XML", StringComparison.OrdinalIgnoreCase);
            return xml > 0 ? identifier.Substring(0, xml + 4) : identifier;
        }

        /// <summary>Whether <paramref name="aml"/> has a device of the GSD type <paramref name="identifier"/>.</summary>
        public static bool HasType(XDocument aml, string identifier) =>
            ElementsWithRole(aml, "Device").Any(d => d.Descendants("Attribute").Any(a =>
                (string?)a.Attribute("Name") == "TypeIdentifier"
                && string.Equals(a.Element("Value")?.Value, identifier, StringComparison.OrdinalIgnoreCase)));

        /// <summary>DAP identifier of a GSD device (else its first GSD identifier); null when it is not a GSD device.</summary>
        private static string? HeadIdentifier(XElement device)
        {
            List<string> ids = device.Descendants("Attribute")
                .Where(a => (string?)a.Attribute("Name") == "TypeIdentifier")
                .Select(a => a.Element("Value")?.Value ?? string.Empty)
                .Where(v => v.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (ids.Count == 0)
                return null;
            return ids.FirstOrDefault(v => v.IndexOf("/DAP/", StringComparison.OrdinalIgnoreCase) >= 0) ?? ids[0];
        }

        private static IEnumerable<XElement> ElementsWithRole(XDocument doc, string role) =>
            doc.Descendants("InternalElement").Where(e => e.Elements("SupportedRoleClass")
                .Any(r => string.Equals((string?)r.Attribute("RefRoleClassPath"), RolePrefix + role, StringComparison.Ordinal)));
    }
}
