using System;
using System.Collections.Generic;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    public class DeviceGenerationItemReport
    {
        public string DeviceName { get; set; } = string.Empty;
        public string TypeKey { get; set; } = string.Empty;
        public bool Created { get; set; }
        public bool Skipped { get; set; }
        public string? Error { get; set; }
    }

    public class DevicesGenerationService
    {
        private readonly Project _project;
        private readonly Dictionary<string, CatalogEntry> _catalog;

        public DevicesGenerationService(Project project, List<CatalogEntry> catalog)
        {
            _project = project;
            _catalog = catalog.ToDictionary(e => e.TypeKey, StringComparer.OrdinalIgnoreCase);
        }

        public List<DeviceGenerationItemReport> Generate(
            IEnumerable<DeviceSpec> deviceSpecs,
            IReadOnlyDictionary<string, string>? rootItemNames = null)
        {
            var results = new List<DeviceGenerationItemReport>();

            foreach (var spec in deviceSpecs)
            {
                var report = new DeviceGenerationItemReport { DeviceName = spec.DeviceName, TypeKey = spec.TypeKey };

                try
                {
                    if (DevicesAndNetworksService.FindDeviceByName(_project, spec.DeviceName) != null)
                    {
                        report.Skipped = true;
                        results.Add(report);
                        continue;
                    }

                    if (!_catalog.TryGetValue(spec.TypeKey, out var entry))
                    {
                        report.Error = $"TypeKey '{spec.TypeKey}' no present al catàleg.";
                        results.Add(report);
                        continue;
                    }

                    if (CatalogService.IsGsdIdentifier(entry.Identifier))
                    {
                        report.Error = $"Dispositiu GSD '{spec.DeviceName}' no importat: cal un golden AML " +
                                       $"que el contingui o inserir-lo manualment a TIA.";
                        results.Add(report);
                        continue;
                    }

                    string itemName = DeviceNameToItemName(spec, rootItemNames);
                    Device? device = null;
                    var errors = new List<string>();

                    // A station type without identifier (ET 200eco "station") is created through its
                    // head module: the catalog entry with the same order number that has one.
                    CatalogEntry createEntry = entry;
                    if (string.IsNullOrWhiteSpace(entry.Identifier) && !string.IsNullOrWhiteSpace(entry.Mlfb))
                        createEntry = _catalog.Values.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Identifier)
                            && string.Equals(e.Mlfb, entry.Mlfb, StringComparison.OrdinalIgnoreCase)) ?? entry;

                    foreach (string identifier in BuildIdentifiers(createEntry, spec.Firmware))
                    {
                        try
                        {
                            device = CreateInRightGroup(identifier, itemName, spec.DeviceName);
                            break;
                        }
                        catch (Exception ex)
                        {
                            errors.Add(ex.Message);
                        }
                    }

                    if (device == null)
                        report.Error = "No s'ha pogut crear: " + string.Join(" | ", errors);
                    else
                        report.Created = true;
                }
                catch (Exception ex)
                {
                    report.Error = ex.Message;
                }

                results.Add(report);
            }
            return results;
        }

        /// <summary>
        /// I/O devices (ET 200SP, drives…) go to "Ungrouped devices", as TIA does and as the GSD devices
        /// imported from AML; devices with software (PLC, HMI) stay at the top level. The kind is known
        /// only after creation: a device with software created in the ungrouped group is recreated at the top.
        /// </summary>
        private Device CreateInRightGroup(string identifier, string itemName, string deviceName)
        {
            Device? ungrouped = null;
            try
            {
                ungrouped = _project.UngroupedDevicesGroup.Devices.CreateWithItem(identifier, itemName, deviceName);
            }
            catch (EngineeringException)
            {
                // Not allowed there: create it at the top level.
            }
            if (ungrouped != null)
            {
                if (TagsExportService.FindSoftwareContainer(ungrouped) == null)
                    return ungrouped;
                ungrouped.Delete();
            }
            return _project.Devices.CreateWithItem(identifier, itemName, deviceName);
        }

        private static string DeviceNameToItemName(DeviceSpec spec, IReadOnlyDictionary<string, string>? rootItemNames)
        {
            if (rootItemNames != null
                && rootItemNames.TryGetValue(spec.DeviceName, out string? name)
                && name?.Length > 0)
                return name;
            return spec.DeviceName;
        }

        private static List<string> BuildIdentifiers(CatalogEntry entry, string? firmware)
        {
            var list = new List<string>();
            void Add(string identifier)
            {
                if (!list.Contains(identifier, StringComparer.OrdinalIgnoreCase))
                    list.Add(identifier);
            }

            string mlfb = entry.Mlfb;
            string compact = "OrderNumber:" + mlfb;
            string styled = "OrderNumber:" + InsertStandardSpacing(mlfb);

            // The device's own firmware first: the catalog identifier carries the version of the
            // project it was extracted from (e.g. .../V3.0 while this device is V3.1).
            if (!string.IsNullOrWhiteSpace(firmware))
            {
                string fw = firmware!.Trim();
                string catalogId = entry.Identifier ?? string.Empty;
                int slash = catalogId.LastIndexOf('/');
                if (catalogId.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase) && slash > 0)
                    Add(catalogId.Substring(0, slash) + "/" + fw);
                Add(styled + "/" + fw);
                Add(compact + "/" + fw);
            }

            if (entry.Identifier?.Length > 0)
                Add(entry.Identifier);
            Add(compact);
            Add(styled);

            return list;
        }

        private static string InsertStandardSpacing(string mlfb)
        {
            if (mlfb.Length > 4)
                return mlfb.Substring(0, 4) + " " + mlfb.Substring(4);
            return mlfb;
        }
    }
}