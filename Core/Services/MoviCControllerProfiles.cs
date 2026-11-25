using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// How a SEW MOVI-C controller lays out its PROFINET modules, learned from a reference AML
    /// (the template project or the catalog GSD AML). The controllers differ: UHX25 has 8 safety
    /// slots and "8PD_InOut" modules, UHX45 16 slots, UHX65 24 slots and "8PD" modules, and each
    /// uses another PROFIsafe module.
    /// </summary>
    public sealed class MoviCControllerProfile
    {
        /// <summary>DAP type identifier of the controller head.</summary>
        public string HeadIdentifier { get; set; } = string.Empty;

        /// <summary>"GSD:GSDML-...XML" part of the identifiers.</summary>
        public string GsdFile { get; set; } = string.Empty;

        /// <summary>Slot of the first process-data module (after the safety slots).</summary>
        public int FirstPdSlot { get; set; }

        /// <summary>Full identifier of the PROFIsafe module, empty when the reference has none.</summary>
        public string SafetyIdentifier { get; set; } = string.Empty;

        /// <summary>"{0}PD_InOut" or "{0}PD": module id for a number of process-data words.</summary>
        public string PdPattern { get; set; } = "{0}PD_InOut";

        /// <summary>Input / output bytes of the PROFIsafe module (from the reference addresses; 0 = unknown).</summary>
        public int SafetyInputBytes { get; set; }

        public int SafetyOutputBytes { get; set; }

        public int SafetySlots => Math.Max(0, FirstPdSlot - 1);

        public string PdIdentifier(int words) =>
            GsdFile + "/M/" + string.Format(CultureInfo.InvariantCulture, PdPattern, words);
    }

    public static class MoviCControllerProfiles
    {
        private static readonly Regex PdModule = new Regex(@"/M/(\d+)PD(_InOut)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>One profile per controller head identifier found in the AML (first device wins).</summary>
        public static Dictionary<string, MoviCControllerProfile> FromAml(string amlPath)
        {
            var profiles = new Dictionary<string, MoviCControllerProfile>(StringComparer.OrdinalIgnoreCase);
            XDocument doc = XDocument.Load(amlPath);
            foreach (XElement device in doc.Descendants().Where(e => e.Name.LocalName == "InternalElement"))
            {
                // A device = element whose direct items include a MOVI-C controller DAP.
                List<(XElement Item, string Id, int? Pos)> items = device.Elements()
                    .Where(e => e.Name.LocalName == "InternalElement")
                    .SelectMany(e => new[] { e }.Concat(e.Elements().Where(x => x.Name.LocalName == "InternalElement")))
                    .Select(e => (e, Attribute(e, "TypeIdentifier"), Position(e)))
                    .Where(t => t.Item2.Length > 0)
                    .ToList();
                var head = items.FirstOrDefault(i => i.Id.IndexOf("MOVI-C-CONTROLLER", StringComparison.OrdinalIgnoreCase) >= 0
                                                     && i.Id.IndexOf("/DAP/", StringComparison.OrdinalIgnoreCase) > 0
                                                     && i.Id.IndexOf("#", StringComparison.Ordinal) < 0);
                if (head.Item == null || profiles.ContainsKey(head.Id))
                    continue;

                string gsdFile = head.Id.Substring(0, head.Id.IndexOf("/DAP/", StringComparison.OrdinalIgnoreCase));
                var pds = items.Where(i => PdModule.IsMatch(i.Id) && i.Pos.HasValue).ToList();
                if (pds.Count == 0)
                    continue;
                var safety = items.FirstOrDefault(i => i.Id.IndexOf("/M/FPD", StringComparison.OrdinalIgnoreCase) > 0);
                Match pd = PdModule.Match(pds[0].Id);
                (int inBits, int outBits) = safety.Item != null ? AddressLengths(safety.Item) : (0, 0);
                profiles[head.Id] = new MoviCControllerProfile
                {
                    HeadIdentifier = head.Id,
                    GsdFile = gsdFile,
                    FirstPdSlot = pds.Min(p => p.Pos!.Value),
                    SafetyIdentifier = safety.Item != null ? safety.Id : string.Empty,
                    PdPattern = pd.Groups[2].Success ? "{0}PD_InOut" : "{0}PD",
                    SafetyInputBytes = (inBits + 7) / 8,
                    SafetyOutputBytes = (outBits + 7) / 8,
                };
            }
            return profiles;
        }

        /// <summary>Input and output length in bits of a module (its "Address" attributes, any depth).</summary>
        internal static (int Input, int Output) AddressLengths(XElement module)
        {
            int input = 0, output = 0;
            foreach (XElement address in module.Descendants().Where(e => e.Name.LocalName == "Attribute" && (string?)e.Attribute("Name") == "Address"))
            {
                foreach (XElement entry in address.Elements().Where(e => e.Name.LocalName == "Attribute"))
                {
                    string ioType = Attribute(entry, "IoType");
                    if (!int.TryParse(Attribute(entry, "Length"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int length))
                        continue;
                    if (ioType.Equals("Input", StringComparison.OrdinalIgnoreCase))
                        input = Math.Max(input, length);
                    else if (ioType.Equals("Output", StringComparison.OrdinalIgnoreCase))
                        output = Math.Max(output, length);
                }
            }
            return (input, output);
        }

        /// <summary>
        /// Real input / output size in bytes of every module type in the AML, by TypeIdentifier (first
        /// module of each type wins). The sizes are fixed by the module type in TIA.
        /// </summary>
        public static Dictionary<string, (int InputBytes, int OutputBytes)> ModuleSizesFromAml(string amlPath)
        {
            var sizes = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
            XDocument doc = XDocument.Load(amlPath);
            foreach (XElement item in doc.Descendants().Where(e => e.Name.LocalName == "InternalElement"))
            {
                string id = Attribute(item, "TypeIdentifier");
                if (id.Length == 0 || sizes.ContainsKey(id))
                    continue;
                // The module and its built-in submodules (they carry no TypeIdentifier of their own).
                (int inBits, int outBits) = AddressLengths(item);
                if (inBits + outBits > 0)
                    sizes[id] = ((inBits + 7) / 8, (outBits + 7) / 8);
            }
            return sizes;
        }

        private static string Attribute(XElement element, string name)
        {
            XElement? attribute = element.Elements().FirstOrDefault(e => e.Name.LocalName == "Attribute" && (string?)e.Attribute("Name") == name);
            XElement? value = attribute?.Elements().FirstOrDefault(e => e.Name.LocalName == "Value");
            return value?.Value.Trim() ?? string.Empty;
        }

        private static int? Position(XElement element) =>
            int.TryParse(Attribute(element, "PositionNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : (int?)null;
    }
}
