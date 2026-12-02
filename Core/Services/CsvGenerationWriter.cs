using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    public class CsvGenerationWriter
    {
        private readonly string _docsDir;

        public CsvGenerationWriter(string docsDir)
        {
            _docsDir = docsDir;
        }

        public void Write(GenerationDocument doc)
        {
            if (!Directory.Exists(_docsDir))
                Directory.CreateDirectory(_docsDir);

            WriteDevices(doc.Devices);
            WriteModules(doc.Modules);
            WriteSubnets(doc.Subnets);
            WriteInterfaces(doc.Interfaces);
            WriteIoTags(doc.IoTags);
            WriteModuleAddresses(doc.ModuleAddresses);
            WriteBlocks(doc.Blocks);
            // PlcTypes\ always mirrors the document (a folder left from an earlier write would come back on import).
            string typesDir = Path.Combine(_docsDir, PlcTypeFiles.FolderName);
            if (Directory.Exists(typesDir))
                Directory.Delete(typesDir, true);
            if (doc.PlcTypes.Count > 0)
                PlcTypeFiles.WriteFolder(typesDir, doc.PlcTypes);
        }

        public void WriteBlocks(List<BlockSpec> blocks)
        {
            if (!Directory.Exists(_docsDir))
                Directory.CreateDirectory(_docsDir);

            string path = Path.Combine(_docsDir, "Blocks.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                foreach (string column in GenerationColumns.BlocksColumns)
                    csv.WriteField(column);
                csv.NextRecord();

                foreach (var b in blocks)
                {
                    csv.WriteField(b.Device);
                    csv.WriteField(b.GroupPath);
                    csv.WriteField(string.IsNullOrWhiteSpace(b.Kind) ? "Block" : b.Kind);
                    csv.WriteField(b.Name);
                    csv.WriteField(b.Namespace);
                    csv.WriteField(b.Number);
                    csv.WriteField(b.AutoNumber);
                    csv.WriteField(b.BlockType);
                    csv.WriteField(b.ProgrammingLanguage);
                    csv.WriteField(b.MemoryLayout);
                    csv.WriteField(b.Title);
                    csv.WriteField(b.Comment);
                    csv.WriteField(b.SourceFile);
                    csv.NextRecord();
                }
            }
        }

        private void WriteDevices(List<DeviceSpec> devices)
        {
            string path = Path.Combine(_docsDir, "Devices.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.DeviceName);
                csv.WriteField(GenerationColumns.Group);
                csv.WriteField(GenerationColumns.TypeKey);
                csv.WriteField(GenerationColumns.Firmware);
                csv.WriteField(GenerationColumns.Comment);
                csv.NextRecord();

                foreach (var d in devices)
                {
                    csv.WriteField(d.DeviceName);
                    csv.WriteField(d.Group);
                    csv.WriteField(d.TypeKey);
                    csv.WriteField(d.Firmware);
                    csv.WriteField(d.Comment);
                    csv.NextRecord();
                }
            }
        }

        private void WriteModules(List<ModuleSpec> modules)
        {
            string path = Path.Combine(_docsDir, "Modules.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.Device);
                csv.WriteField(GenerationColumns.ModuleName);
                csv.WriteField(GenerationColumns.Slot);
                csv.WriteField(GenerationColumns.TypeKey);
                csv.WriteField(GenerationColumns.Comment);
                csv.WriteField(GenerationColumns.BaseUnit);
                csv.NextRecord();

                foreach (var m in modules)
                {
                    csv.WriteField(m.Device);
                    csv.WriteField(m.ModuleName);
                    csv.WriteField(m.Slot);
                    csv.WriteField(m.TypeKey);
                    csv.WriteField(m.Comment);
                    csv.WriteField(m.BaseUnit);
                    csv.NextRecord();
                }
            }
        }

        private void WriteSubnets(List<SubnetSpec> subnets)
        {
            string path = Path.Combine(_docsDir, "Subnets.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.Name);
                csv.WriteField(GenerationColumns.SubnetType);
                csv.NextRecord();

                foreach (var s in subnets)
                {
                    csv.WriteField(s.Name);
                    csv.WriteField(s.SubnetType);
                    csv.NextRecord();
                }
            }
        }

        private void WriteInterfaces(List<InterfaceSpec> interfaces)
        {
            string path = Path.Combine(_docsDir, "Interfaces.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.Device);
                csv.WriteField(GenerationColumns.InterfaceItem);
                csv.WriteField(GenerationColumns.Subnet);
                csv.WriteField(GenerationColumns.IpAddress);
                csv.WriteField(GenerationColumns.SubnetMask);
                csv.WriteField(GenerationColumns.PnDeviceName);
                csv.WriteField(GenerationColumns.MasterIoSystem);
                csv.WriteField(GenerationColumns.MasterIoSystemNumber);
                csv.NextRecord();

                foreach (var i in interfaces)
                {
                    csv.WriteField(i.Device);
                    csv.WriteField(i.InterfaceItem);
                    csv.WriteField(i.Subnet);
                    csv.WriteField(i.IpAddress);
                    csv.WriteField(i.SubnetMask);
                    csv.WriteField(i.PnDeviceName);
                    csv.WriteField(i.MasterIoSystem);
                    csv.WriteField(i.MasterIoSystemNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                    csv.NextRecord();
                }
            }
        }

        private void WriteIoTags(List<IoTagSpec> ioTags)
        {
            string path = Path.Combine(_docsDir, "IoTags.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.Device);
                csv.WriteField(GenerationColumns.IoDevice);
                csv.WriteField(GenerationColumns.ModuleName);
                csv.WriteField(GenerationColumns.SubModuleName);
                csv.WriteField(GenerationColumns.TagTable);
                csv.WriteField(GenerationColumns.Name);
                csv.WriteField(GenerationColumns.Type);
                csv.WriteField(GenerationColumns.Address);
                csv.WriteField(GenerationColumns.Comment);
                csv.NextRecord();

                foreach (var t in ioTags)
                {
                    csv.WriteField(t.Device);
                    csv.WriteField(t.IoDevice);
                    csv.WriteField(t.ModuleName);
                    csv.WriteField(t.SubModuleName);
                    csv.WriteField(t.TagTable);
                    csv.WriteField(t.Name);
                    csv.WriteField(t.Type);
                    csv.WriteField(t.Address);
                    csv.WriteField(t.Comment);
                    csv.NextRecord();
                }
            }
        }

        private void WriteModuleAddresses(List<ModuleAddressSpec> addresses)
        {
            string path = Path.Combine(_docsDir, "ModuleAddresses.csv");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            using (var csv = new CsvWriter(writer, CreateConfig()))
            {
                csv.WriteField(GenerationColumns.Device);
                csv.WriteField(GenerationColumns.ModuleName);
                csv.WriteField(GenerationColumns.SubModuleName);
                csv.WriteField(GenerationColumns.TypeIdentifier);
                csv.WriteField(GenerationColumns.IoType);
                csv.WriteField(GenerationColumns.StartAddress);
                csv.WriteField(GenerationColumns.Length);
                csv.NextRecord();

                foreach (var a in addresses)
                {
                    csv.WriteField(a.Device);
                    csv.WriteField(a.ModuleName);
                    csv.WriteField(a.SubModuleName);
                    csv.WriteField(a.TypeIdentifier);
                    csv.WriteField(a.IoType);
                    csv.WriteField(a.StartAddress);
                    csv.WriteField(a.Length);
                    csv.NextRecord();
                }
            }
        }

        private static CsvConfiguration CreateConfig()
        {
            return new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                TrimOptions = TrimOptions.Trim,
            };
        }
    }
}
