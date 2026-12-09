using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Types;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Imports the PLC data types the I/O tags use (catalog tag templates, e.g. "PD MDX90A_IN") into each
    /// PLC that has such tags, before the tags are created. A type that already exists anywhere in the
    /// PLC's "PLC data types" is left as it is; a missing one is imported into its folder (GroupPath).
    /// </summary>
    public sealed class PlcTypesGenerationService
    {
        private readonly Project _project;

        public PlcTypesGenerationService(Project project)
        {
            _project = project;
        }

        public sealed class Report
        {
            public int Imported;
            public int Existing;
            public List<string> Errors { get; } = new List<string>();
        }

        public Report Generate(GenerationDocument doc)
        {
            var report = new Report();
            if (doc.PlcTypes.Count == 0)
                return report;

            // PLCs whose tags use a PLC data type ("..."), and the ones each needs.
            var byPlc = doc.IoTags
                .Where(t => t.Type.Length > 1 && t.Type.StartsWith("\"") && t.Type.EndsWith("\""))
                .GroupBy(t => t.Device, StringComparer.OrdinalIgnoreCase);
            foreach (var plcTags in byPlc)
            {
                var names = plcTags.Select(t => t.Type.Substring(1, t.Type.Length - 2)).Distinct(StringComparer.OrdinalIgnoreCase);
                List<PlcTypeDefinition> needed = PlcTypeFiles.Closure(names, doc.PlcTypes, out List<string> missing);
                foreach (string m in missing)
                    report.Errors.Add($"{plcTags.Key}: PLC data type \"{m}\" is not in the project database.");

                PlcSoftware? software = FindSoftware(plcTags.Key);
                if (software == null)
                {
                    report.Errors.Add($"{plcTags.Key}: PLC not found; its PLC data types are not imported.");
                    continue;
                }

                foreach (PlcTypeDefinition type in needed)
                {
                    if (FindType(software.TypeGroup, type.Name) != null)
                    {
                        report.Existing++;
                        Console.WriteLine($"  [EXISTS] {plcTags.Key}·\"{type.Name}\"");
                        continue;
                    }
                    string file = Path.Combine(Path.GetTempPath(), $"tiao_plctype_{Guid.NewGuid():N}.xml");
                    try
                    {
                        File.WriteAllText(file, type.Xml, new UTF8Encoding(true));
                        PlcTypeGroup group = EnsureGroup(software.TypeGroup, type.GroupPath);
                        try
                        {
                            group.Types.Import(new FileInfo(file), ImportOptions.None, SWImportOptions.None);
                        }
                        catch
                        {
                            group.Types.Import(new FileInfo(file), ImportOptions.SkipInactiveCultures, SWImportOptions.IgnoreMissingReferencedObjects);
                        }
                        report.Imported++;
                        Console.WriteLine($"  [IMPORT] {plcTags.Key}·\"{type.Name}\"" + (type.GroupPath.Length > 0 ? $"  ({type.GroupPath})" : string.Empty));
                    }
                    catch (Exception ex)
                    {
                        report.Errors.Add($"{plcTags.Key}: PLC data type \"{type.Name}\": {ex.Message}");
                        Console.WriteLine($"  [ERROR]  {plcTags.Key}·\"{type.Name}\": {ex.Message}");
                    }
                    finally
                    {
                        try { File.Delete(file); } catch { /* best effort */ }
                    }
                }
            }
            return report;
        }

        private PlcSoftware? FindSoftware(string deviceName)
        {
            try
            {
                Device? device = DevicesAndNetworksService.FindDeviceByName(_project, deviceName);
                return device == null ? null : TagsExportService.FindSoftwareContainer(device)?.Software as PlcSoftware;
            }
            catch
            {
                return null;
            }
        }

        private static PlcType? FindType(PlcTypeGroup group, string name)
        {
            PlcType? type = group.Types.Find(name);
            if (type != null)
                return type;
            foreach (PlcTypeUserGroup child in group.Groups)
            {
                type = FindType(child, name);
                if (type != null)
                    return type;
            }
            return null;
        }

        private static PlcTypeGroup EnsureGroup(PlcTypeGroup root, string groupPath)
        {
            PlcTypeGroup current = root;
            foreach (string segment in (groupPath ?? string.Empty).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                current = current.Groups.Find(segment) ?? (PlcTypeGroup)current.Groups.Create(segment);
            return current;
        }
    }
}
