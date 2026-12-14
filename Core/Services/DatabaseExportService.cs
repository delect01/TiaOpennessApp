using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Database;

namespace TiaOpennessApp.Services
{
    public class DatabaseExportService
    {
        private const string CatalogFileName = "Catalog.csv";

        public string DefaultDbPath
        {
            get { return AppPaths.DatabasePath; }
        }

        public DbExportResult ExportToCsv(string? dbPath = null, string? outputDir = null, string? catalogPath = null)
        {
            var stopwatch = Stopwatch.StartNew();
            var result = new DbExportResult();

            string resolvedDbPath = string.IsNullOrWhiteSpace(dbPath) ? DefaultDbPath : dbPath!;
            resolvedDbPath = Path.GetFullPath(resolvedDbPath);

            if (string.IsNullOrWhiteSpace(outputDir))
            {
                result.Errors.Add("Output folder is required (there is no default folder).");
                result.Elapsed = stopwatch.Elapsed;
                return result;
            }
            string resolvedOutputDir = Path.GetFullPath(outputDir!);

            string? catalogFile = string.IsNullOrWhiteSpace(catalogPath) ? ResolveCatalogPath(resolvedOutputDir) : catalogPath;
            if (catalogFile == null)
            {
                result.Errors.Add("Catalog CSV is required: give its path, or an output folder inside a folder that has catalog\\.");
                result.Elapsed = stopwatch.Elapsed;
                return result;
            }
            string resolvedCatalogPath = Path.GetFullPath(catalogFile);

            result.DbPath = resolvedDbPath;
            result.OutputDir = resolvedOutputDir;
            result.CatalogPath = resolvedCatalogPath;

            if (!File.Exists(resolvedDbPath))
            {
                result.Errors.Add($"Database not found: {resolvedDbPath}");
                result.Elapsed = stopwatch.Elapsed;
                return result;
            }

            try
            {
                Directory.CreateDirectory(resolvedOutputDir);

                string? catalogDirectory = Path.GetDirectoryName(resolvedCatalogPath);
                if (!string.IsNullOrEmpty(catalogDirectory))
                    Directory.CreateDirectory(catalogDirectory!);

                using (var connection = new SqliteConnection($"Data Source={resolvedDbPath};Mode=ReadOnly"))
                {
                    connection.Open();
                    bool hasKitId = ProjectDatabase.GetSchemaVersion(connection) >= 3;
                    bool hasBaseUnit = ProjectDatabase.GetSchemaVersion(connection) >= 5;

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "Devices.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "Devices.csv"),
                            withBom: true,
                            // Schema v3+: KitId column (approved kit of each device).
                            header: hasKitId
                                ? new[] { "DeviceName", "Group", "TypeKey", "Firmware", "Comment", "KitId" }
                                : new[] { "DeviceName", "Group", "TypeKey", "Firmware", "Comment" },
                            sql: hasKitId
                                ? "SELECT device_name, group_name, type_key, firmware, comment, kit_id FROM devices ORDER BY rowid;"
                                : "SELECT device_name, group_name, type_key, firmware, comment FROM devices ORDER BY rowid;",
                            map: r => hasKitId
                                ? new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5) }
                                : new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4) }),
                    });

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "Modules.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "Modules.csv"),
                            withBom: true,
                            // Schema v5+: BaseUnit column (ET 200SP BaseUnit = potential group).
                            header: hasBaseUnit
                                ? new[] { "Device", "ModuleName", "Slot", "TypeKey", "Comment", "BaseUnit" }
                                : new[] { "Device", "ModuleName", "Slot", "TypeKey", "Comment" },
                            sql: hasBaseUnit
                                ? "SELECT device, module_name, slot, type_key, comment, base_unit FROM modules ORDER BY id;"
                                : "SELECT device, module_name, slot, type_key, comment FROM modules ORDER BY id;",
                            map: r => hasBaseUnit
                                ? new[] { Text(r, 0), Text(r, 1), Number(r, 2), Text(r, 3), Text(r, 4), Text(r, 5) }
                                : new[] { Text(r, 0), Text(r, 1), Number(r, 2), Text(r, 3), Text(r, 4) }),
                    });

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "Subnets.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "Subnets.csv"),
                            withBom: true,
                            header: new[] { "Name", "SubnetType" },
                            sql: "SELECT name, subnet_type FROM subnets ORDER BY rowid;",
                            map: r => new[] { Text(r, 0), Text(r, 1) }),
                    });

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "Interfaces.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "Interfaces.csv"),
                            withBom: true,
                            header: new[] { "Device", "InterfaceItem", "Subnet", "IPAddress", "SubnetMask", "PNDeviceName", "MasterIOSystem", "MasterIOSystemNumber" },
                            sql: "SELECT device, interface_item, subnet, ip_address, subnet_mask, pn_device_name, master_io_system, master_io_system_number FROM interfaces ORDER BY id;",
                            map: r => new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6), Text(r, 7) }),
                    });

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "ModuleAddresses.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "ModuleAddresses.csv"),
                            withBom: true,
                            header: new[] { "Device", "ModuleName", "SubModuleName", "TypeIdentifier", "IoType", "StartAddress", "Length" },
                            sql: "SELECT device, module_name, sub_module_name, type_identifier, io_type, start_address, length FROM module_addresses ORDER BY id;",
                            map: r => new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Number(r, 5), Number(r, 6) }),
                    });

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = Path.Combine(resolvedOutputDir, "IoTags.csv"),
                        Count = WriteFile(connection,
                            Path.Combine(resolvedOutputDir, "IoTags.csv"),
                            withBom: true,
                            header: new[] { "Device", "IoDevice", "ModuleName", "SubModuleName", "TagTable", "Name", "Type", "Address", "Comment" },
                            sql: "SELECT device, io_device, module_name, sub_module_name, tag_table, name, type, address, comment FROM io_tags ORDER BY id;",
                            map: r => new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5), Text(r, 6), Text(r, 7), Text(r, 8) }),
                    });

                    // Schema v2+: program blocks manifest (CsvHelper writes bool? as True/False).
                    // Only when there are blocks: TIAO hardware databases have none, their program lives
                    // in <P>\Program and --program-to-csv writes Blocks.csv into the same <P>\Csv folder,
                    // so an existing Blocks.csv is left alone.
                    if (HasRows(connection, "blocks"))
                    {
                        result.FileCounts.Add(new DbFileCount
                        {
                            FileName = Path.Combine(resolvedOutputDir, "Blocks.csv"),
                            Count = WriteFile(connection,
                                Path.Combine(resolvedOutputDir, "Blocks.csv"),
                                withBom: true,
                                header: GenerationColumns.BlocksColumns,
                                sql: "SELECT device, group_path, kind, name, namespace, number, auto_number, block_type, " +
                                     "programming_language, memory_layout, title, comment, source_file FROM blocks ORDER BY id;",
                                map: r => new[]
                                {
                                    Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Number(r, 5),
                                    r.IsDBNull(6) ? null : (r.GetInt64(6) != 0 ? "True" : "False"),
                                    Text(r, 7), Text(r, 8), Text(r, 9), Text(r, 10), Text(r, 11), Text(r, 12),
                                }),
                        });
                    }

                    // Schema v4+: PLC data types of the I/O tags, one XML per type under PlcTypes\<group>\.
                    // The folder always mirrors the database (a stale one would come back on the next import).
                    string staleTypesDir = Path.Combine(resolvedOutputDir, PlcTypeFiles.FolderName);
                    if (Directory.Exists(staleTypesDir))
                        Directory.Delete(staleTypesDir, true);
                    if (ProjectDatabase.TableExists(connection, "plc_types") && HasRows(connection, "plc_types"))
                    {
                        var plcTypes = new List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition>();
                        using (var command = connection.CreateCommand())
                        {
                            command.CommandText = "SELECT name, group_path, xml FROM plc_types ORDER BY name;";
                            using (var reader = command.ExecuteReader())
                                while (reader.Read())
                                    plcTypes.Add(new TiaOpennessApp.Models.Catalog.PlcTypeDefinition
                                    {
                                        Name = reader.GetString(0),
                                        GroupPath = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                                        Xml = reader.GetString(2),
                                    });
                        }
                        string typesDir = Path.Combine(resolvedOutputDir, PlcTypeFiles.FolderName);
                        PlcTypeFiles.WriteFolder(typesDir, plcTypes);
                        result.FileCounts.Add(new DbFileCount { FileName = typesDir, Count = plcTypes.Count });
                    }

                    result.FileCounts.Add(new DbFileCount
                    {
                        FileName = resolvedCatalogPath,
                        Count = WriteFile(connection,
                            resolvedCatalogPath,
                            withBom: false,
                            header: new[] { "TypeKey", "MLFB", "TiaVersion", "Description", "Role", "Identifier" },
                            sql: "SELECT type_key, mlfb, tia_version, description, role, identifier FROM catalog ORDER BY rowid;",
                            map: r => new[] { Text(r, 0), Text(r, 1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5) }),
                    });
                }
            }
            catch (Exception ex)
            {
                var message = new StringBuilder(ex.Message);
                for (Exception? inner = ex.InnerException; inner != null; inner = inner.InnerException)
                    message.Append(" | ").Append(inner.GetType().Name).Append(": ").Append(inner.Message);

                result.Errors.Add(message.ToString());
            }

            result.Success = result.Errors.Count == 0;
            result.Elapsed = stopwatch.Elapsed;
            return result;
        }

        private static int WriteFile(
            SqliteConnection connection,
            string path,
            bool withBom,
            string[] header,
            string sql,
            Func<SqliteDataReader, string?[]> map)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sql;

                using (var reader = command.ExecuteReader())
                using (var writer = new StreamWriter(path, false, new UTF8Encoding(withBom)))
                using (var csv = new CsvWriter(writer, CreateConfig()))
                {
                    foreach (string column in header)
                        csv.WriteField(column);
                    csv.NextRecord();

                    int count = 0;
                    while (reader.Read())
                    {
                        foreach (string? value in map(reader))
                            csv.WriteField(value);
                        csv.NextRecord();
                        count++;
                    }

                    return count;
                }
            }
        }

        private static bool HasRows(SqliteConnection connection, string table)
        {
            if (!ProjectDatabase.TableExists(connection, table))
                return false;
            using (SqliteCommand command = connection.CreateCommand())
            {
                command.CommandText = $"SELECT EXISTS (SELECT 1 FROM {table});";
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
            }
        }

        private static string? Text(SqliteDataReader reader, int index)
        {
            return reader.IsDBNull(index) ? null : reader.GetString(index);
        }

        private static string? Number(SqliteDataReader reader, int index)
        {
            return reader.IsDBNull(index)
                ? null
                : reader.GetInt64(index).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>catalog\Catalog.csv next to the output folder's parent, or null when there is none.</summary>
        private static string? ResolveCatalogPath(string outputDir)
        {
            string? parent = SafeParent(outputDir);
            return parent != null ? Path.Combine(parent, "catalog", CatalogFileName) : null;
        }

        private static string? SafeParent(string path)
        {
            try
            {
                DirectoryInfo? parent = Directory.GetParent(path);
                return parent == null ? null : parent.FullName;
            }
            catch
            {
                return null;
            }
        }

        private static CsvConfiguration CreateConfig()
        {
            return new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                MissingFieldFound = null,
                BadDataFound = null,
                TrimOptions = TrimOptions.Trim,
            };
        }
    }
}
