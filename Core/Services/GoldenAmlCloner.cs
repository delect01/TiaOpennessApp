using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>A device to add to a golden AML by copying an existing device of the same type.</summary>
    public sealed class AmlCloneRequest
    {
        public string NewName { get; set; } = string.Empty;

        /// <summary>Preferred template: a device of the golden with the same type (by name).</summary>
        public string? TemplateName { get; set; }

        /// <summary>Fallback: any golden device containing this TypeIdentifier (catalog identifier).</summary>
        public string? TypeIdentifier { get; set; }

        /// <summary>Optional IP for the copied interface, so the import does not see a duplicate address.</summary>
        public string? IpAddress { get; set; }

        /// <summary>
        /// Module / submodule names of the new device: among several devices of the same type, the one
        /// whose items have the most of these names is copied (e.g. two gateways with different drives).
        /// </summary>
        public IReadOnlyCollection<string>? ModuleNames { get; set; }
    }

    public sealed class AmlCloneReport
    {
        public List<string> Cloned { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// Adds devices to a golden AML (CAx export of a TIA project) by deep-copying a device of the
    /// same type. GSD devices cannot be created through Openness without the gsdml licence, but they
    /// can be imported from AML; this lets new or renamed GSD devices be generated as long as the
    /// golden contains at least one device of the same type.
    /// The copy gets new IDs and the new name (device and head module). Subnet / IO-system / tag
    /// links live outside the device and are not copied: the normal generation steps connect it.
    /// </summary>
    public static class GoldenAmlCloner
    {
        private const string DeviceRole = "AutomationProjectConfigurationRoleClassLib/Device";

        /// <summary>Names of the device (station) elements in the AML.</summary>
        public static List<string> ListDeviceNames(string amlPath) =>
            Devices(XDocument.Load(amlPath)).Select(e => (string?)e.Attribute("Name") ?? string.Empty).ToList();

        /// <summary>Writes <paramref name="outAml"/> = <paramref name="inAml"/> + one copy per request.</summary>
        public static AmlCloneReport AddClones(string inAml, string outAml, IReadOnlyList<AmlCloneRequest> requests)
        {
            var report = new AmlCloneReport();
            XDocument doc = XDocument.Load(inAml);
            List<XElement> devices = Devices(doc).ToList();

            foreach (AmlCloneRequest request in requests)
            {
                if (devices.Any(d => SameName(d, request.NewName)))
                {
                    report.Errors.Add($"{request.NewName}: already in the golden AML.");
                    continue;
                }

                XElement? template = null;
                if (!string.IsNullOrWhiteSpace(request.TemplateName))
                    template = devices.FirstOrDefault(d => SameName(d, request.TemplateName!));
                if (template == null && !string.IsNullOrWhiteSpace(request.TypeIdentifier))
                {
                    string identifier = request.TypeIdentifier!;
                    template = BestModuleMatch(devices.Where(d => TypeIdentifiers(d)
                        .Any(t => string.Equals(t, identifier, StringComparison.OrdinalIgnoreCase))), request.ModuleNames);

                    // Last resort: a device from the same GSDML file (the stored identifier may be a
                    // module's instead of the DAP's).
                    string? file = GsdFile(identifier);
                    if (template == null && file != null)
                        template = BestModuleMatch(devices.Where(d => TypeIdentifiers(d)
                            .Any(t => string.Equals(GsdFile(t), file, StringComparison.OrdinalIgnoreCase))), request.ModuleNames);
                }
                if (template == null)
                {
                    report.Errors.Add($"{request.NewName}: no device of the same type in the golden AML to copy.");
                    continue;
                }

                var clone = new XElement(template);
                RenewIds(clone);
                string templateName = (string?)template.Attribute("Name") ?? string.Empty;
                foreach (XElement item in clone.Descendants("InternalElement").Where(e => SameName(e, templateName)))
                    item.SetAttributeValue("Name", request.NewName);
                clone.SetAttributeValue("Name", request.NewName);

                // Head module carries the visible device name in TIA (GSD devices).
                XElement? head = clone.Descendants("InternalElement").FirstOrDefault(e => e.Elements("Attribute")
                    .Any(a => (string?)a.Attribute("Name") == "DeviceItemType" && a.Element("Value")?.Value == "HeadModule"));
                head?.SetAttributeValue("Name", request.NewName);

                RemoveForeignModules(clone, head, request);

                if (!string.IsNullOrWhiteSpace(request.IpAddress))
                {
                    foreach (XElement address in clone.Descendants("Attribute")
                                 .Where(a => (string?)a.Attribute("Name") == "NetworkAddress"))
                        address.SetElementValue("Value", request.IpAddress);
                }

                template.AddAfterSelf(clone);
                devices.Add(clone);
                report.Cloned.Add($"{request.NewName} (copy of {template.Attribute("Name")?.Value})");
            }

            doc.Save(outAml);
            return report;
        }

        /// <summary>
        /// The copy keeps only the template modules the new device also has: a MOVI-C controller copied
        /// from another one must not bring that controller's axis modules (they would occupy the slots of
        /// the new device's own modules, which the module step plugs afterwards). Only when the request
        /// lists module names besides the head; otherwise the copy keeps every module.
        /// </summary>
        private static void RemoveForeignModules(XElement clone, XElement? head, AmlCloneRequest request)
        {
            if (head == null || request.ModuleNames == null)
                return;
            var wanted = new HashSet<string>(request.ModuleNames, StringComparer.OrdinalIgnoreCase);
            wanted.Remove(request.NewName);
            if (wanted.Count == 0)
                return;

            XElement? rack = head.Parent;
            if (rack == null)
                return;
            foreach (XElement module in rack.Elements("InternalElement").Where(e => e != head).ToList())
            {
                string name = (string?)module.Attribute("Name") ?? string.Empty;
                if (!wanted.Contains(name))
                    module.Remove();
            }
        }

        private static IEnumerable<XElement> Devices(XDocument doc) =>
            doc.Descendants("InternalElement").Where(e => e.Elements("SupportedRoleClass")
                .Any(r => string.Equals((string?)r.Attribute("RefRoleClassPath"), DeviceRole, StringComparison.Ordinal)));

        private static IEnumerable<string> TypeIdentifiers(XElement device) =>
            device.Descendants("Attribute")
                .Where(a => (string?)a.Attribute("Name") == "TypeIdentifier")
                .Select(a => a.Element("Value")?.Value ?? string.Empty);

        /// <summary>"GSD:GSDML-…XML" part of a GSD identifier, or null.</summary>
        private static string? GsdFile(string identifier)
        {
            if (!identifier.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase))
                return null;
            int end = identifier.IndexOf(".XML", StringComparison.OrdinalIgnoreCase);
            return end > 0 ? identifier.Substring(0, end + 4) : null;
        }

        private static XElement? BestModuleMatch(IEnumerable<XElement> candidates, IReadOnlyCollection<string>? moduleNames)
        {
            List<XElement> list = candidates.ToList();
            if (list.Count <= 1 || moduleNames == null || moduleNames.Count == 0)
                return list.FirstOrDefault();
            var wanted = new HashSet<string>(moduleNames, StringComparer.OrdinalIgnoreCase);
            return list
                .Select((d, index) => (Device: d, Index: index, Score: d.Descendants("InternalElement")
                    .Select(e => (string?)e.Attribute("Name") ?? string.Empty)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count(wanted.Contains)))
                .OrderByDescending(x => x.Score).ThenBy(x => x.Index)
                .First().Device;
        }

        private static bool SameName(XElement element, string name) =>
            string.Equals((string?)element.Attribute("Name"), name, StringComparison.OrdinalIgnoreCase);

        private static void RenewIds(XElement root)
        {
            foreach (XElement element in root.DescendantsAndSelf())
            {
                XAttribute? id = element.Attribute("ID");
                if (id != null)
                    id.Value = Guid.NewGuid().ToString();
            }
        }
    }
}
