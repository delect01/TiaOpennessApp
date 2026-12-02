using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Creates the I/O tags of the catalog tag templates: every module of a type with templates gets one
    /// tag per template, at the module's I/Q start + offset, and the PLC data types those tags use are
    /// added to the document (imported into the PLC before the tags at generation).
    /// </summary>
    public static class TagTemplateExpander
    {
        public sealed class Outcome
        {
            public int Tags;
            public int Modules;
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Errors { get; } = new List<string>();
        }

        public static Outcome Expand(GenerationDocument doc, string plcName, IReadOnlyList<TagTemplate> templates,
            IReadOnlyList<PlcTypeDefinition> plcTypes)
        {
            var outcome = new Outcome();
            if (templates.Count == 0)
                return outcome;

            var byType = templates.GroupBy(t => t.TypeKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(doc.IoTags.Where(t => string.Equals(t.Device, plcName, StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            var usedPlcTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (ModuleSpec module in doc.Modules)
            {
                if (!byType.TryGetValue(module.TypeKey, out List<TagTemplate>? moduleTemplates))
                    continue;
                // The module's own I/Q range; for the head of a GSD device without one (robot: the I/O is in
                // GSD submodules DIO1, DIO2... with no module rows), the first I/Q range of the device.
                bool isHead = (module.Slot ?? 0) == 0
                    && string.Equals(module.ModuleName, module.Device, StringComparison.OrdinalIgnoreCase);
                ModuleAddressSpec? Start(string ioType) => doc.ModuleAddresses.FirstOrDefault(a =>
                        string.Equals(a.Device, module.Device, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(a.ModuleName, module.ModuleName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(a.IoType, ioType, StringComparison.OrdinalIgnoreCase))
                    ?? (isHead ? doc.ModuleAddresses.FirstOrDefault(a =>
                        string.Equals(a.Device, module.Device, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(a.IoType, ioType, StringComparison.OrdinalIgnoreCase)
                        && !doc.Modules.Any(m => string.Equals(m.Device, a.Device, StringComparison.OrdinalIgnoreCase)
                                                 && string.Equals(m.ModuleName, a.ModuleName, StringComparison.OrdinalIgnoreCase)))
                       : null);

                int before = outcome.Tags;
                foreach (TagTemplate t in moduleTemplates)
                {
                    string name = t.Expand(t.Name, module.ModuleName, module.Device);
                    ModuleAddressSpec? range = Start(t.IoType);
                    if (range == null)
                    {
                        outcome.Warnings.Add($"{module.Device}/{module.ModuleName}: no fixed {t.IoType} address (TIA assigns it); tag '{name}' not created.");
                        continue;
                    }
                    int bytes = (range.Length + 7) / 8;
                    if (t.ByteOffset >= bytes)
                    {
                        outcome.Errors.Add($"{module.Device}/{module.ModuleName}: tag '{name}' at byte {t.ByteOffset} is outside the module's {bytes} {t.IoType} byte(s).");
                        continue;
                    }
                    if (!names.Add(name))
                    {
                        outcome.Errors.Add($"{module.Device}/{module.ModuleName}: tag name '{name}' is already used in PLC {plcName}.");
                        continue;
                    }

                    int byteNo = range.StartAddress + t.ByteOffset;
                    int bits = CatalogDatabase.DataTypeBits(t.DataType);
                    string address = t.PlcTypeName != null || bits == 1
                        ? $"%{t.IoType}{byteNo}.{t.BitOffset}"
                        : $"%{t.IoType}{(bits == 8 ? "B" : bits == 16 ? "W" : bits == 32 ? "D" : "L")}{byteNo}";
                    string table = t.Expand(string.IsNullOrWhiteSpace(t.TagTable) ? TagTemplate.DevicePlaceholder : t.TagTable,
                        module.ModuleName, module.Device);
                    doc.IoTags.Add(new IoTagSpec
                    {
                        Device = plcName,
                        IoDevice = module.Device,
                        ModuleName = range.ModuleName,
                        SubModuleName = range.SubModuleName,
                        TagTable = table,
                        Name = name,
                        Type = t.DataType,
                        Address = address,
                        Comment = t.Expand(t.Comment, module.ModuleName, module.Device),
                    });
                    if (t.PlcTypeName != null)
                        usedPlcTypes.Add(t.PlcTypeName);
                    outcome.Tags++;
                }
                if (outcome.Tags > before)
                    outcome.Modules++;
            }

            List<PlcTypeDefinition> needed = PlcTypeFiles.Closure(usedPlcTypes, plcTypes, out List<string> missing);
            foreach (string m in missing)
                outcome.Errors.Add($"PLC data type \"{m}\" used by a tag template is not in the catalog.");
            foreach (PlcTypeDefinition type in needed)
                if (!doc.PlcTypes.Any(p => string.Equals(p.Name, type.Name, StringComparison.OrdinalIgnoreCase)))
                    doc.PlcTypes.Add(type);
            return outcome;
        }

        /// <summary>Parses "12" or "12.3" (byte[.bit]).</summary>
        public static bool TryParseOffset(string text, out int byteOffset, out int bitOffset)
        {
            byteOffset = bitOffset = 0;
            string[] parts = (text ?? string.Empty).Trim().Split('.');
            if (parts.Length < 1 || parts.Length > 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out byteOffset))
                return false;
            return parts.Length == 1 || int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out bitOffset);
        }
    }
}
