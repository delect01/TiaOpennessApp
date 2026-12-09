using System;
using System.Collections.Generic;
using System.Linq;
using TiaOpennessApp.Models;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    public class DocsExportReport
    {
        public int Devices { get; set; }
        public int Modules { get; set; }
        public int Subnets { get; set; }
        public int Interfaces { get; set; }
        public int Tags { get; set; }
        public int ModuleAddresses { get; set; }
        public int Blocks { get; set; }
        public List<string> BlockErrors { get; set; } = new List<string>();
        public List<string> TypeKeysResolved = new List<string>();
        public List<string> TypeKeysMissing = new List<string>();
        public string OutputDir { get; set; } = string.Empty;
    }

    /// <summary>
    /// Genera els documents d'entrada (CSV) a partir d'un projecte real exportat
    /// o d'un JSON de `NetworkDeviceInfo`. Els CSV es generen amb les columnes
    /// definides a <see cref="GenerationColumns"/> i llestos per a
    /// <c>--generate-project</c>.
    /// </summary>
    public class DocsExportService
    {
        private const int BusAdapterSlot = 127;
        private readonly string _docsDir;
        private readonly List<CatalogEntry> _catalog;

        public DocsExportService(string docsDir, List<CatalogEntry> catalog)
        {
            _docsDir = docsDir;
            _catalog = catalog ?? new List<CatalogEntry>();
        }

        public DocsExportReport Export(List<NetworkDeviceInfo>? devices, List<IoTagSpec>? ioTags, List<ModuleAddressSpec>? moduleAddresses, List<BlockSpec>? blocks = null)
        {
            var report = new DocsExportReport { OutputDir = _docsDir };
            if (devices == null || devices.Count == 0)
                throw new InvalidOperationException("No hi ha cap dispositiu per exportar.");

            var doc = new GenerationDocument();

            // Modules.csv escriu noms de mòdul sanejats ("DQ 16x24VDC/0.5A ST_1" →
            // "DQ16x24VDC05AST_1"). IoTags/ModuleAddresses els han de fer servir
            // igual, o la generació no troba el mòdul. Clau: "Device|NomOriginal".
            var moduleNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (NetworkDeviceInfo device in devices)
            {
                var modules = device.Modules ?? new List<NetworkModuleInfo>();
                NetworkModuleInfo? root = CatalogService.FindRoot(device, modules);

                if (root == null)
                {
                    Console.WriteLine($"  (avís hw) '{device.DeviceName}': sense mòdul root detectable; no s'escriu a Devices.csv.");
                    Console.WriteLine(
                        $"      StationType='{device.StationType}' OrderNumber='{device.DeviceOrderNumber}' " +
                        $"mòduls amb referència={modules.Count}");
                    foreach (NetworkModuleInfo m in modules.Take(4))
                        Console.WriteLine($"      mòdul: {m.Name} [{m.OrderNumber}] [{m.TypeIdentifier}]");
                    foreach (string raw in (device.ItemsWithoutOrderNumber ?? new List<string>()).Take(6))
                        Console.WriteLine($"      sense ref: {raw}");
                    continue;
                }

                string deviceTypeKey = ResolveTypeKey(root.OrderNumber, root.TypeName, report);
                if (string.IsNullOrEmpty(root.OrderNumber) && CatalogService.IsGsdIdentifier(root.TypeIdentifier))
                    Console.WriteLine($"  GSD '{device.DeviceName}': no order number, identified by its GSD type → {deviceTypeKey} [{root.TypeIdentifier}]");
                doc.Devices.Add(new DeviceSpec
                {
                    DeviceName = device.DeviceName,
                    Group = DeriveGroup(device.StationType),
                    TypeKey = deviceTypeKey,
                    Firmware = ExtractFirmware(root),
                    Comment = device.StationType,
                });

                // Per als dispositius GSD, l'item estació (nom == nom del dispositiu)
                // comparteix slot amb el mòdul real de xarxa (ex. slot 0). Si el slot està
                // duplicat, descartem la fila 'nom == dispositiu': l'estació es crea amb el
                // dispositiu i la fila real és el root. Per a Siemens la fila root és única
                // al seu slot i es conserva.
                var slotCounts = modules
                    .GroupBy(m => m.PositionNumber)
                    .ToDictionary(g => g.Key, g => g.Count());

                // GSD: l'item estació (nom d'usuari o nom del dispositiu) i el mòdul
                // auto-anomenat (Name == TypeName) comparteixen slot i OrderNumber
                // (p. ex. 'UM6B_PR' i 'MDX61B+DFE32B V1.4' a slot 0). En mantenim un de
                // sol per slot+ordre: preferim l'auto-anomenat; sinó, el primer.
                var duplicateSkips = new HashSet<NetworkModuleInfo>();
                foreach (var dupGroup in modules
                    .Where(m => !CatalogService.IsWildcard(m.OrderNumber))
                    .GroupBy(m => new { m.PositionNumber, m.OrderNumber }))
                {
                    if (dupGroup.Count() <= 1)
                        continue;
                    NetworkModuleInfo preferred = dupGroup
                            .FirstOrDefault(m => string.Equals(m.Name, m.TypeName, StringComparison.OrdinalIgnoreCase))
                        ?? dupGroup.First();
                    foreach (NetworkModuleInfo candidate in dupGroup)
                    {
                        if (!ReferenceEquals(candidate, preferred))
                            duplicateSkips.Add(candidate);
                    }
                }

                foreach (NetworkModuleInfo module in modules)
                {
                    if (CatalogService.IsWildcard(module.OrderNumber))
                        continue;

                    if (duplicateSkips.Contains(module))
                        continue;

                    if (module.Name.Equals(device.DeviceName, StringComparison.OrdinalIgnoreCase)
                        && slotCounts.TryGetValue(module.PositionNumber, out int count)
                        && count > 1)
                        continue;

                    string typeKey = ResolveTypeKey(module.OrderNumber, module.TypeName, report);
                    // The root item (or its duplicate in the same slot); by order number alone only when the
                    // root is not one of the items (station order number). A module in another slot that
                    // shares the head's order number (IFM AL1100 "4 Ports") is not the root.
                    bool sameOrder = module.OrderNumber.Equals(root.OrderNumber, StringComparison.OrdinalIgnoreCase);
                    bool isRoot = modules.Contains(root)
                        ? sameOrder && module.PositionNumber == root.PositionNumber
                        : sameOrder;
                    int? slot = module.PositionNumber == BusAdapterSlot ? null : module.PositionNumber;

                    // TIA's own name: the program's hardware constants ("25PN~25PN_10") are built from it.
                    string sanitizedName = string.IsNullOrWhiteSpace(module.Name) ? typeKey : module.Name.Trim();
                    if (!string.IsNullOrEmpty(module.Name))
                        moduleNameMap[device.DeviceName + "|" + module.Name] = sanitizedName;

                    doc.Modules.Add(new ModuleSpec
                    {
                        Device = device.DeviceName,
                        ModuleName = sanitizedName,
                        Slot = slot,
                        TypeKey = typeKey,
                        Comment = isRoot ? "Root" : module.TypeName,
                        BaseUnit = string.IsNullOrWhiteSpace(module.BaseUnit) ? null : module.BaseUnit,
                    });
                }
            }

            doc.Subnets.AddRange(BuildSubnets(devices));
            BuildInterfaces(devices, doc);
            if (ioTags != null)
            {
                foreach (IoTagSpec tag in ioTags)
                {
                    string ioDevice = string.IsNullOrWhiteSpace(tag.IoDevice) ? tag.Device : tag.IoDevice;
                    string original = tag.ModuleName;
                    tag.ModuleName = MapModuleName(moduleNameMap, ioDevice, original);
                    if (string.Equals(tag.SubModuleName, original, StringComparison.Ordinal))
                        tag.SubModuleName = tag.ModuleName;
                }
                doc.IoTags.AddRange(ioTags);
            }
            if (moduleAddresses != null)
            {
                foreach (ModuleAddressSpec addr in moduleAddresses)
                {
                    string original = addr.ModuleName;
                    addr.ModuleName = MapModuleName(moduleNameMap, addr.Device, original);
                    if (string.Equals(addr.SubModuleName, original, StringComparison.Ordinal))
                        addr.SubModuleName = addr.ModuleName;
                }
                doc.ModuleAddresses.AddRange(moduleAddresses);
            }
            if (blocks != null)
                doc.Blocks.AddRange(blocks);

            var writer = new CsvGenerationWriter(_docsDir);
            writer.Write(doc);

            report.Devices = doc.Devices.Count;
            report.Modules = doc.Modules.Count;
            report.Subnets = doc.Subnets.Count;
            report.Interfaces = doc.Interfaces.Count;
            report.Tags = doc.IoTags.Count;
            report.ModuleAddresses = doc.ModuleAddresses.Count;
            report.Blocks = doc.Blocks.Count;
            return report;
        }

        private string ResolveTypeKey(string orderNumber, string typeName, DocsExportReport report)
        {
            // Prioritat 1: derivar el TypeKey del nom del tipus (estable i inequívoc).
            // El catàleg es genera amb ToTypeKey(TypeName), així que aquesta equivalència
            // sempre és correcta. Evita l'ambigüitat quan diversos fabricants comparteixen
            // un mateix MLFB (ex. '182xxxxx' per a SEW i DFE).
            string derived = CatalogService.ToTypeKey(typeName);

            // Prioritat 0: a real order number decides the hardware. Types with the same name and another
            // order number (IM 155-6 PN ST 6AU01 / 6AU02) have distinct keys; several types with one
            // order number (IFM AL1100 head and "4 Ports" module) are told apart by the name.
            if (CatalogService.IsRealMlfb(orderNumber))
            {
                string mlfb = CatalogService.NormalizeMlfb(orderNumber);
                List<CatalogEntry> sameMlfb = _catalog.Where(e =>
                    CatalogService.NormalizeMlfb(e.Mlfb).Equals(mlfb, StringComparison.OrdinalIgnoreCase)).ToList();
                CatalogEntry? match = sameMlfb.FirstOrDefault(e => e.TypeKey.Equals(derived, StringComparison.OrdinalIgnoreCase))
                    ?? sameMlfb.FirstOrDefault(e => e.TypeKey.Equals(CatalogService.DistinctTypeKey(derived, mlfb), StringComparison.OrdinalIgnoreCase))
                    ?? (sameMlfb.Count == 1 ? sameMlfb[0] : null);
                if (match != null)
                {
                    if (!report.TypeKeysResolved.Contains(match.TypeKey))
                        report.TypeKeysResolved.Add(match.TypeKey);
                    return match.TypeKey;
                }
            }

            if (derived.Length > 0)
            {
                CatalogEntry? byName = _catalog.FirstOrDefault(e =>
                    e.TypeKey.Equals(derived, StringComparison.OrdinalIgnoreCase));
                if (byName != null)
                {
                    if (!report.TypeKeysResolved.Contains(byName.TypeKey))
                        report.TypeKeysResolved.Add(byName.TypeKey);
                    return byName.TypeKey;
                }
            }

            // Prioritat 2: resolució per MLFB normalitzat.
            // (an empty order number, e.g. a GSD station identified by its GSD type, matches nothing)
            string normalized = CatalogService.NormalizeMlfb(orderNumber);
            CatalogEntry? entry = normalized.Length == 0 ? null : _catalog.FirstOrDefault(e =>
                CatalogService.NormalizeMlfb(e.Mlfb).Equals(normalized, StringComparison.OrdinalIgnoreCase));

            if (entry != null && entry.TypeKey.Length > 0)
            {
                if (!report.TypeKeysResolved.Contains(entry.TypeKey))
                    report.TypeKeysResolved.Add(entry.TypeKey);
                return entry.TypeKey;
            }

            string fallback = CatalogService.ToTypeKey(typeName);
            if (fallback.Length > 0)
            {
                string missing = $"{normalized} -> {fallback}";
                if (!report.TypeKeysMissing.Contains(missing))
                    report.TypeKeysMissing.Add(missing);
                Console.WriteLine($"  (avís) '{normalized}': TypeKey no present al catàleg; s'usa '{fallback}'. Cal afegir-lo a Catalog.csv.");
            }
            return fallback;
        }

        private string ExtractFirmware(NetworkModuleInfo root)
        {
            // The device's own firmware (read from TIA) first; the catalog identifier only as a fallback.
            if (!string.IsNullOrWhiteSpace(root.Firmware))
                return root.Firmware.Trim();
            if (string.IsNullOrWhiteSpace(root.OrderNumber))
                return string.Empty;

            string mlfb = CatalogService.NormalizeMlfb(root.OrderNumber);
            CatalogEntry? entry = _catalog.FirstOrDefault(e =>
                CatalogService.NormalizeMlfb(e.Mlfb).Equals(mlfb, StringComparison.OrdinalIgnoreCase));

            string identifier = entry?.Identifier ?? string.Empty;
            if (string.IsNullOrWhiteSpace(identifier))
                return string.Empty;

            int slash = identifier.LastIndexOf('/');
            if (slash < 0 || slash == identifier.Length - 1)
                return string.Empty;

            string version = identifier.Substring(slash + 1).Trim();
            // Only something that looks like a version ("V3.0", "4.2"), not the last part of a GSD id ("16I/16O").
            if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^[Vv]?\d+([.,]\d+)*$"))
                return string.Empty;
            return version;
        }

        private static string DeriveGroup(string stationType)
        {
            string s = (stationType ?? string.Empty).ToUpperInvariant();
            if (s.Contains("CPU") || s.Contains("S7-1500") || s.Contains("S7-1200"))
                return "CPUs";
            if (s.Contains("ET200") || s.Contains("ET 200") || s.Contains("RACK"))
                return "Racks";
            if (s.Contains("DRIVE") || s.Contains("ROBOT"))
                return "Drives";
            return string.Empty;
        }

        private static string MapModuleName(Dictionary<string, string> map, string device, string moduleName)
        {
            if (string.IsNullOrEmpty(moduleName))
                return moduleName;
            return map.TryGetValue(device + "|" + moduleName, out string? sanitized) ? sanitized : moduleName;
        }

        /// <summary>
        /// Module name written to the documents: only letters, digits and '_', starting with a letter
        /// ("4Ports_1" → "M_4Ports_1"). Generation matches it against the TIA item names the same way.
        /// </summary>
        /// <summary>
        /// Module name as extractions before 2026-11-20 stored it (only letters, digits and '_', "M_" when
        /// it did not start with a letter). Extraction now keeps TIA's name; this is only used to find the
        /// TIA item of a module in databases extracted earlier.
        /// </summary>
        public static string SanitizeModuleName(string? name, string typeKey)
        {
            if (string.IsNullOrWhiteSpace(name))
                name = typeKey;

            var builder = new System.Text.StringBuilder(name!.Length);
            foreach (char c in name!)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                    builder.Append(c);
            }

            string result = builder.ToString();
            if (result.Length == 0 || !char.IsLetter(result[0]))
                result = "M_" + result;
            if (result.Length == 0)
                result = typeKey;
            return result;
        }

        private static List<SubnetSpec> BuildSubnets(List<NetworkDeviceInfo> devices)
        {
            var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (NetworkDeviceInfo device in devices)
                foreach (NetworkInterfaceInfo iface in device.Interfaces)
                {
                    string subnet = iface.Subnet ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(subnet)
                        || subnet.Equals("Not connected", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool ethernet = IsEthernetLike(iface.InterfaceType);
                    if (map.TryGetValue(subnet, out bool current))
                        map[subnet] = current || ethernet;
                    else
                        map[subnet] = ethernet;
                }

            return map
                .Select(kvp => new SubnetSpec { Name = kvp.Key, SubnetType = kvp.Value ? "PN/IE" : "PROFIBUS" })
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void BuildInterfaces(List<NetworkDeviceInfo> devices, GenerationDocument doc)
        {
            foreach (NetworkDeviceInfo device in devices)
                foreach (NetworkInterfaceInfo iface in device.Interfaces)
                {
                    string subnet = iface.Subnet ?? string.Empty;
                    if (subnet.Equals("Not connected", StringComparison.OrdinalIgnoreCase))
                        subnet = string.Empty;

                    string mask = iface.SubnetMask ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(mask) && !string.IsNullOrWhiteSpace(iface.IpAddress ?? string.Empty))
                        mask = "255.255.255.0";

                    doc.Interfaces.Add(new InterfaceSpec
                    {
                        Device = device.DeviceName,
                        InterfaceItem = iface.InterfaceName ?? string.Empty,
                        Subnet = subnet,
                        IpAddress = iface.IpAddress ?? string.Empty,
                        SubnetMask = mask,
                        PnDeviceName = SanitizePnDeviceName(iface.PnDeviceName),
                        MasterIoSystem = iface.MasterIoSystem ?? string.Empty,
                        MasterIoSystemNumber = iface.MasterIoSystemNumber,
                    });
                }
        }

        private static bool IsEthernetLike(string? interfaceType)
        {
            string t = (interfaceType ?? string.Empty).ToUpperInvariant();
            return t.Contains("ETHERNET") || t.Contains("PROFINET") || t.Contains(" PN ")
                || t.StartsWith("PN", StringComparison.Ordinal) || t.StartsWith("IE", StringComparison.Ordinal);
        }

        /// <summary>
        /// Converteix un nom PROFINET llegit del projecte origen a un nom vàlid:
        /// conserva lletres, dígits, '_' i '.'; passa ' ' a '-'; suprimeix '--'
        /// i els '-'/'·' inicials o finals. El nom PN de V21 és de sola-lectura a
        /// l'API (auto-naming), així que el nom generat és informatiu.
        /// </summary>
        internal static string SanitizePnDeviceName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            var builder = new System.Text.StringBuilder(name!.Length);
            char prev = '\0';
            foreach (char c in name!.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    builder.Append(c);
                    prev = c;
                }
                else if (c == ' ' || c == '-')
                {
                    if (prev != '-' && prev != '.')
                    {
                        builder.Append('-');
                        prev = '-';
                    }
                }
                else if (c == '.')
                {
                    builder.Append('.');
                    prev = '.';
                }
            }

            string result = builder.ToString().Trim('-', '.');
            if (result.Length == 0)
                return string.Empty;
            if (result.IndexOf("--", StringComparison.Ordinal) >= 0)
                result = result.Replace("--", "-");
            return result;
        }
    }
}