using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Reads the electrical-engineering workbook (one sheet per station, MOTORS, SEW COM) into a
    /// hardware <see cref="GenerationDocument"/>. Every inconsistency found in the workbook is
    /// reported with its sheet, row and column.
    /// </summary>
    /// <remarks>
    /// Layout (2026-11 workbook):
    /// - station sheet: optional CPU block (row "CPU", then DIRECCIÓN/MASCARA/GATEWAY rows per
    ///   interface), station header row with "CABECERA" (head order number), station name on the
    ///   next row, "DIRECCIÓN:" row with the IP; cards "TARJETA n" with order number, BaseUnit and
    ///   start bytes ("BYTE:", "BYTE IN:", "BYTE OUT:"); signal rows E/S, bit, address, symbol,
    ///   @PLC, label, description.
    /// - MOTORS: drive name (V/F-SERVO), MODELO (drive model) and TARJETA BUS
    ///   ("1_Controladora UHX65A_9" = controller 1, axis 9).
    /// - SEW COM: "CABECERA n" + controller name (122PN) and the cable chain.
    /// </remarks>
    public static class EngineeringExcelReader
    {
        public const string PlcIoSystemName = "PROFINET IO-System";
        public const int PlcIoSystemNumber = 100;

        private static readonly Regex MlfbRegex = new Regex(
            @"(?<![A-Z0-9])(\d)([A-Z]{2}\d)[\s-]?(\d{3})-?(\d[A-Z0-9]{4})-?(\d[A-Z0-9]{3})(?![A-Z0-9])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CardRegex = new Regex(@"^\s*TARJETA\s+(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BitAddressRegex = new Regex(@"^\s*([IQEA])\s*(\d+)\.([0-7])\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RangeAddressRegex = new Regex(@"^\s*([IQEA])\s*(\d+)\s*\.\.\s*(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ByteAddressRegex = new Regex(@"^\s*([IQEA])\s*(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex AxisBusRegex = new Regex(@"^\s*(\d+)_\s*Controladora\s+(\S+?)_(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ControllerHeaderRegex = new Regex(@"^\s*CABECERA\s+(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // ------------------------------------------------------------------ public model

        public sealed class Options
        {
            /// <summary>Catalog types used to resolve order numbers to type keys.</summary>
            public IReadOnlyList<CatalogEntry> Catalog { get; set; } = new List<CatalogEntry>();

            /// <summary>Process-data words per axis by drive family (MDX90A = 8, MCX91A = 5).</summary>
            public IDictionary<string, int> AxisWords { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["MDX90A"] = 8,
                ["MCX91A"] = 5,
            };

            /// <summary>MOVI-C controller layouts by head identifier (see <see cref="MoviCControllerProfiles.FromAml"/>).</summary>
            public IDictionary<string, MoviCControllerProfile> Controllers { get; set; } =
                new Dictionary<string, MoviCControllerProfile>(StringComparer.OrdinalIgnoreCase);

            /// <summary>
            /// Purchase bundles used as station heads: bundle order number → components (first = head module,
            /// then BusAdapter / server module). Siemens sells e.g. 6ES7155-6AA00-0BN0 = IM 155-6PN ST + server
            /// module + BA 2xRJ45, a code TIA's catalog does not have.
            /// </summary>
            public IDictionary<string, IReadOnlyList<string>> Bundles { get; set; } = DefaultBundles();

            /// <summary>
            /// First byte for the axes' process data (%IW800/%QW800; null = TIA assigns them). Axes in
            /// SEW COM order, input and output at the same byte, skipping ranges already in use.
            /// </summary>
            public int? AxisAddressStart { get; set; } = 800;

            /// <summary>
            /// Real input / output bytes by module TypeIdentifier (from the reference AML). A card's
            /// address length is the real one; the workbook's byte list gives only the start.
            /// </summary>
            public IDictionary<string, (int InputBytes, int OutputBytes)> ModuleSizes { get; set; } =
                new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);

            /// <summary>First byte for the axes' PROFIsafe modules (null = TIA assigns them). Same rules.</summary>
            public int? SafetyAddressStart { get; set; } = 500;

            /// <summary>Catalog tag templates: every module of a type with templates gets those tags (e.g. SEW axes).</summary>
            public IReadOnlyList<TiaOpennessApp.Models.Catalog.TagTemplate> TagTemplates { get; set; } =
                new List<TiaOpennessApp.Models.Catalog.TagTemplate>();

            /// <summary>Catalog PLC data types (the ones the tag templates use are copied into the project).</summary>
            public IReadOnlyList<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> PlcTypes { get; set; } =
                new List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition>();

            /// <summary>
            /// Catalog kits. A sheet without stations whose first rows name a kit ("R-30iB Plus A05B-2600-S536")
            /// is one device of that kit: name in the cell to its left, IP in a "DIRECCIÓN:" row.
            /// </summary>
            public IReadOnlyList<KitDefinition> Kits { get; set; } = new List<KitDefinition>();

            /// <summary>
            /// GSD devices of the catalog GSD library. Generation copies a GSD device from it as it is (modules
            /// included), so a kit device gets the library device's modules (names, order) when it is there.
            /// </summary>
            public IReadOnlyList<GsdAmlDevice> GsdDevices { get; set; } = new List<GsdAmlDevice>();

            /// <summary>
            /// Copies of each allowed module option added to a kit device (option name → count), used when the
            /// GSD library has no device of the kit's type.
            /// </summary>
            public IDictionary<string, int> KitModuleCounts { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["DIO 1024"] = 4,
            };
        }

        public static Dictionary<string, IReadOnlyList<string>> DefaultBundles() =>
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["6ES7155-6AA00-0BN0"] = new[] { "6ES7155-6AU00-0BN0", "6ES7193-6PA00-0AA0", "6ES7193-6AR00-0AA0" },
                ["6ES7155-6AA01-0BN0"] = new[] { "6ES7155-6AU01-0BN0", "6ES7193-6PA00-0AA0", "6ES7193-6AR00-0AA0" },
                ["6ES7155-6AA02-0BN0"] = new[] { "6ES7155-6AU02-0BN0", "6ES7193-6PA00-0AA0", "6ES7193-6AR00-0AA0" },
            };

        /// <summary>
        /// Reads bundles from a text file, one per line: "bundle;head;component;component…"
        /// ('#' starts a comment). Entries are added to (or replace) <paramref name="bundles"/>.
        /// </summary>
        public static void LoadBundles(string path, IDictionary<string, IReadOnlyList<string>> bundles)
        {
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Split('#')[0].Trim();
                if (line.Length == 0)
                    continue;
                string[] parts = line.Split(';', ',').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
                if (parts.Length < 2)
                    throw new FormatException($"{path}: '{raw}' needs a bundle and at least its head order number.");
                bundles[NormalizeMlfb(parts[0])] = parts.Skip(1).Select(NormalizeMlfb).ToArray();
            }
        }

        private static string NormalizeMlfb(string text)
        {
            Match m = MlfbRegex.Match(text.ToUpperInvariant());
            return m.Success ? NormalizeMlfb(m) : text.Trim();
        }

        public sealed class Result
        {
            public GenerationDocument Document { get; } = new GenerationDocument();
            public List<ParseIssue> Issues { get; } = new List<ParseIssue>();
            public List<string> Info { get; } = new List<string>();

            /// <summary>Types the document uses (catalog types plus generated GSD module types).</summary>
            public List<CatalogEntry> UsedTypes { get; } = new List<CatalogEntry>();

            /// <summary>GSD module types created by the importer (not in the catalog yet).</summary>
            public List<CatalogEntry> NewTypes { get; } = new List<CatalogEntry>();

            public string PlcName { get; set; } = string.Empty;

            /// <summary>Axis modules waiting for an address (assigned once every station is read).</summary>
            internal List<AxisAddress> PendingAxisAddresses { get; } = new List<AxisAddress>();
            public int Errors => Issues.Count(i => i.Level == ParseIssueLevel.Error);
            public int Warnings => Issues.Count(i => i.Level == ParseIssueLevel.Warning);
        }

        // ------------------------------------------------------------------ internals

        private sealed class Sheet
        {
            public string Name = string.Empty;
            public string[][] Rows = Array.Empty<string[]>();

            public string Cell(int row, int col) =>
                row >= 0 && row < Rows.Length && col >= 0 && col < Rows[row].Length ? Rows[row][col] : string.Empty;

            public int Width(int row) => row >= 0 && row < Rows.Length ? Rows[row].Length : 0;
        }

        private sealed class CardInfo
        {
            public int Number;
            public int Row;
            public string Mlfb = string.Empty;
            public string BaseUnitMlfb = string.Empty;
            public string TypeKey = string.Empty;
            public string ModuleName = string.Empty;
            public int? InStart;
            public int InBytes;
            public int? OutStart;
            public int OutBytes;
            public int? PlainStart;     // "BYTE: 1 y 2": direction from the signal rows
            public int PlainBytes;
            public bool HasInputs;
            public bool HasOutputs;
        }

        private sealed class Station
        {
            public Sheet Sheet = null!;
            public int HeaderRow;
            public string Family = string.Empty;
            public string HeadMlfb = string.Empty;

            /// <summary>More order numbers on the header row after the head (server module, BusAdapter).</summary>
            public List<string> ExtraMlfbs = new List<string>();
            public string HeadText = string.Empty;
            public string Cabinet = string.Empty;
            public int[]? Ip;
            public string DeviceName = string.Empty;
            public List<CardInfo> Cards = new List<CardInfo>();
        }

        private sealed class CpuInterface
        {
            public string Label = string.Empty;   // X1
            public int[]? Ip;
            public int[]? Mask;
            public string Subnet = string.Empty;
            public int Row;
        }

        private sealed class Axis
        {
            public string DriveName = string.Empty;
            public string Model = string.Empty;
            public string Family = string.Empty;
            public bool HasSafety;
            public int Controller;
            public string ControllerModel = string.Empty;
            public int Index;
            public int Row;
        }

        // ------------------------------------------------------------------ entry point

        public static Result Read(string path, Options options)
        {
            var result = new Result();
            string file = Path.GetFileName(path);
            if (!File.Exists(path))
            {
                Error(result, file, 0, 0, "File not found.");
                return result;
            }
            if (path.EndsWith(".xls", StringComparison.OrdinalIgnoreCase))
            {
                Error(result, file, 0, 0, "Old .xls format: open it in Excel and save it as .xlsx.");
                return result;
            }

            List<Sheet> sheets;
            try
            {
                sheets = LoadSheets(path);
            }
            catch (Exception ex)
            {
                Error(result, file, 0, 0, "The workbook cannot be read: " + ex.Message);
                return result;
            }

            var catalog = new CatalogIndex(options.Catalog);
            var doc = result.Document;

            // CPU (one per workbook)
            string? cpuName = null;
            List<CpuInterface> cpuInterfaces = new List<CpuInterface>();
            foreach (Sheet sheet in sheets)
            {
                for (int r = 0; r < sheet.Rows.Length; r++)
                {
                    if (!sheet.Cell(r, 0).Trim().Equals("CPU", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (cpuName != null)
                    {
                        Error(result, sheet.Name, r, 0, "Second CPU block: only one CPU per workbook is supported.");
                        continue;
                    }
                    cpuName = ReadCpu(sheet, r, catalog, cpuInterfaces, result);
                }
            }
            if (cpuName == null)
            {
                Error(result, file, 0, 0, "No CPU block found (row with \"CPU\" in column A).");
                cpuName = "PLC";
            }
            result.PlcName = cpuName;

            CpuInterface? field = cpuInterfaces.FirstOrDefault();
            foreach (CpuInterface cpuIf in cpuInterfaces)
            {
                if (cpuIf.Subnet.Length > 0 && !doc.Subnets.Any(s => s.Name.Equals(cpuIf.Subnet, StringComparison.OrdinalIgnoreCase)))
                    doc.Subnets.Add(new SubnetSpec { Name = cpuIf.Subnet, SubnetType = "PN/IE" });
            }
            for (int i = 0; i < cpuInterfaces.Count; i++)
            {
                CpuInterface cpuIf = cpuInterfaces[i];
                // As in the template: X1 → "PROFINET interface_1", PN name "<cpu>.profinet-interface_1".
                Match port = Regex.Match(cpuIf.Label, @"^X(\d+)$", RegexOptions.IgnoreCase);
                string number = port.Success ? port.Groups[1].Value : (i + 1).ToString(CultureInfo.InvariantCulture);
                doc.Interfaces.Add(new InterfaceSpec
                {
                    Device = cpuName,
                    InterfaceItem = "PROFINET interface_" + number,
                    Subnet = cpuIf.Subnet,
                    IpAddress = Ip(cpuIf.Ip),
                    SubnetMask = Ip(cpuIf.Mask),
                    PnDeviceName = (cpuName + ".profinet-interface_" + number).ToLowerInvariant(),
                    MasterIoSystem = PlcIoSystemName,
                    MasterIoSystemNumber = PlcIoSystemNumber + i,
                });
            }

            // Stations
            var stations = new List<Station>();
            foreach (Sheet sheet in sheets)
            {
                for (int r = 0; r < sheet.Rows.Length; r++)
                {
                    if (RowContains(sheet, r, "CABECERA") && FindMlfb(sheet, r) != null)
                        stations.Add(ReadStation(sheet, r, result));
                }
            }

            var usedTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var usedAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var usedIps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (CpuInterface cpuIf in cpuInterfaces)
                if (cpuIf.Ip != null)
                    usedIps[Ip(cpuIf.Ip)] = cpuName;

            foreach (Station station in stations)
                AddStation(station, cpuName, field, catalog, options, usedTags, usedAddresses, usedIps, result);

            // SEW controllers and axes
            ReadDrives(sheets, cpuName, field, catalog, options, usedIps, result);

            // Devices of catalog kits (robots): one per sheet that names a kit.
            ReadKitDevices(sheets, cpuName, field, catalog, options, usedIps, usedTags, usedAddresses, result);
            AssignAxisAddresses(options, result);
            CheckAddressOverlaps(result);

            // Tags of the catalog tag templates (SEW axis modules...), once every address is known.
            TagTemplateExpander.Outcome templated = TagTemplateExpander.Expand(result.Document, cpuName, options.TagTemplates, options.PlcTypes);
            if (templated.Tags > 0)
                result.Info.Add($"Tag templates: {templated.Tags} tag(s) for {templated.Modules} module(s), "
                    + $"{result.Document.PlcTypes.Count} PLC data type(s).");
            foreach (string warning in templated.Warnings)
                Warning(result, "Tag templates", 0, 0, warning);
            foreach (string error in templated.Errors)
                Error(result, "Tag templates", 0, 0, error);

            result.UsedTypes.AddRange(catalog.Used.Values.OrderBy(t => t.TypeKey, StringComparer.OrdinalIgnoreCase));
            result.NewTypes.AddRange(catalog.Created);
            return result;
        }

        // ------------------------------------------------------------------ CPU

        private static string ReadCpu(Sheet sheet, int row, CatalogIndex catalog, List<CpuInterface> interfaces, Result result)
        {
            string name = FirstText(sheet, row, 1, s => !MlfbRegex.IsMatch(s) && !s.Trim().Equals("CPU", StringComparison.OrdinalIgnoreCase));
            if (name.Length == 0)
            {
                Error(result, sheet.Name, row, 1, "CPU block without a name.");
                name = "PLC";
            }
            string? mlfb = FindMlfb(sheet, row);
            string typeKey = string.Empty;
            if (mlfb == null)
                Error(result, sheet.Name, row, 0, $"CPU '{name}': no order number.");
            else
                typeKey = catalog.Resolve(mlfb, CatalogItemRole.Root, result, sheet.Name, row, $"CPU '{name}'");

            result.Document.Devices.Add(new DeviceSpec
            {
                DeviceName = name,
                TypeKey = typeKey,
                Comment = FirstText(sheet, row, 12, s => s.Length > 0),
            });

            // Interfaces: DIRECCIÓN (label X1) followed by MASCARA (subnet name).
            CpuInterface? current = null;
            for (int r = row + 1; r < Math.Min(sheet.Rows.Length, row + 12); r++)
            {
                if (RowContains(sheet, r, "CABECERA"))
                    break;
                string key = sheet.Cell(r, 3).Trim().TrimEnd(':').ToUpperInvariant();
                if (key.StartsWith("DIRECCI", StringComparison.Ordinal))
                {
                    current = new CpuInterface { Ip = Octets(sheet, r, 4), Label = sheet.Cell(r, 8).Trim(), Row = r };
                    if (current.Ip == null)
                        Error(result, sheet.Name, r, 4, $"CPU '{name}': invalid IP address.");
                    if (current.Label.Length == 0)
                        current.Label = "X" + (interfaces.Count + 1);
                    interfaces.Add(current);
                }
                else if (key.StartsWith("MASCARA", StringComparison.Ordinal) && current != null)
                {
                    current.Mask = Octets(sheet, r, 4);
                    current.Subnet = sheet.Cell(r, 8).Trim();
                    if (current.Mask == null)
                        Error(result, sheet.Name, r, 4, $"CPU '{name}' {current.Label}: invalid subnet mask.");
                    if (current.Subnet.Length == 0)
                        Error(result, sheet.Name, r, 8, $"CPU '{name}' {current.Label}: no subnet name.");
                }
                else if (key.StartsWith("GATEWAY", StringComparison.Ordinal))
                {
                    int[]? gw = Octets(sheet, r, 4);
                    if (gw != null && current != null)
                        result.Info.Add($"CPU '{name}' {current.Label}: gateway {Ip(gw)} (set it in TIA, not generated).");
                }
            }
            if (interfaces.Count == 0)
                Error(result, sheet.Name, row, 0, $"CPU '{name}': no DIRECCIÓN/MASCARA rows.");
            return name;
        }

        // ------------------------------------------------------------------ stations

        private static Station ReadStation(Sheet sheet, int row, Result result)
        {
            var station = new Station
            {
                Sheet = sheet,
                HeaderRow = row,
                Family = sheet.Cell(row, 1).Trim(),
                HeadMlfb = FindMlfb(sheet, row) ?? string.Empty,
                HeadText = sheet.Cell(row, 12).Trim(),
                Cabinet = sheet.Cell(row + 1, 9).Trim(),
            };
            for (int c = 0; c < sheet.Width(row); c++)
            {
                foreach (Match m in MlfbRegex.Matches(sheet.Cell(row, c)))
                {
                    string mlfb = NormalizeMlfb(m);
                    if (!mlfb.Equals(station.HeadMlfb, StringComparison.OrdinalIgnoreCase)
                        && !station.ExtraMlfbs.Contains(mlfb, StringComparer.OrdinalIgnoreCase))
                        station.ExtraMlfbs.Add(mlfb);
                }
            }
            for (int r = row + 1; r < Math.Min(sheet.Rows.Length, row + 4); r++)
            {
                if (sheet.Cell(r, 3).Trim().ToUpperInvariant().StartsWith("DIRECCI", StringComparison.Ordinal))
                {
                    station.Ip = Octets(sheet, r, 4);
                    if (station.Ip == null)
                        Error(result, sheet.Name, r, 4, $"Station '{station.Cabinet}': invalid IP address.");
                    break;
                }
            }
            if (station.Cabinet.Length == 0)
                Error(result, sheet.Name, row + 1, 9, "Station without a name (cabinet).");
            else if (!station.Cabinet.Equals(sheet.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                Warning(result, sheet.Name, row + 1, 9, $"Station name '{station.Cabinet}' differs from the sheet name '{sheet.Name}'.");
            if (station.Ip == null)
                Error(result, sheet.Name, row, 0, $"Station '{station.Cabinet}': no DIRECCIÓN row.");

            station.DeviceName = station.Ip != null
                ? "PN" + station.Ip[3].ToString("00", CultureInfo.InvariantCulture)
                : station.Cabinet;

            // Cards up to the next station header
            int end = sheet.Rows.Length;
            for (int r = row + 1; r < sheet.Rows.Length; r++)
            {
                if (RowContains(sheet, r, "CABECERA") && FindMlfb(sheet, r) != null)
                {
                    end = r;
                    break;
                }
            }
            CardInfo? card = null;
            for (int r = row + 1; r < end; r++)
            {
                int cardNumber = CardNumber(sheet, r, out int cardCol);
                if (cardNumber > 0)
                {
                    card = ReadCard(sheet, r, cardNumber, cardCol, result);
                    if (station.Cards.Any(c => c.Number == cardNumber))
                        Error(result, sheet.Name, r, cardCol, $"TARJETA {cardNumber} appears twice.");
                    station.Cards.Add(card);
                }
            }
            return station;
        }

        private static CardInfo ReadCard(Sheet sheet, int row, int number, int cardCol, Result result)
        {
            var card = new CardInfo { Number = number, Row = row };

            // Order numbers after the TARJETA cell: module first, BaseUnit (6ES7193-...) after it.
            for (int c = cardCol + 1; c < sheet.Width(row); c++)
            {
                foreach (Match m in MlfbRegex.Matches(sheet.Cell(row, c)))
                {
                    string mlfb = NormalizeMlfb(m);
                    if (mlfb.StartsWith("6ES7193", StringComparison.OrdinalIgnoreCase))
                    {
                        if (card.BaseUnitMlfb.Length == 0)
                            card.BaseUnitMlfb = mlfb;
                    }
                    else if (card.Mlfb.Length == 0)
                    {
                        card.Mlfb = mlfb;
                    }
                }
                if (card.Mlfb.Length > 0 && card.BaseUnitMlfb.Length > 0)
                    break;
            }
            if (card.Mlfb.Length == 0)
                Error(result, sheet.Name, row, cardCol, $"TARJETA {number}: no module order number.");

            // Start bytes
            for (int c = 0; c < Math.Min(cardCol, sheet.Width(row)); c++)
            {
                string label = sheet.Cell(row, c).Trim().ToUpperInvariant();
                if (label == "BYTE:")
                {
                    card.PlainStart = Int(sheet.Cell(row, c + 1));
                    card.PlainBytes = 1 + CountMoreBytes(sheet.Cell(row, c + 2));
                }
                else if (label == "BYTE IN:")
                {
                    card.InStart = Int(sheet.Cell(row, c + 1));
                    card.InBytes = 1 + CountMoreBytes(sheet.Cell(row, c + 2));
                }
                else if (label == "BYTE OUT:")
                {
                    card.OutStart = Int(sheet.Cell(row, c + 1));
                    card.OutBytes = 1 + CountMoreBytes(sheet.Cell(row, c + 2));
                }
            }
            if (card.PlainStart == null && card.InStart == null && card.OutStart == null)
                Warning(result, sheet.Name, row, 1, $"TARJETA {number}: no start byte (BYTE: / BYTE IN: / BYTE OUT:).");
            return card;
        }

        private static void AddStation(
            Station station,
            string plcName,
            CpuInterface? field,
            CatalogIndex catalog,
            Options options,
            Dictionary<string, string> usedTags,
            Dictionary<string, string> usedAddresses,
            Dictionary<string, string> usedIps,
            Result result)
        {
            Sheet sheet = station.Sheet;
            var doc = result.Document;
            string device = station.DeviceName;

            if (doc.Devices.Any(d => d.DeviceName.Equals(device, StringComparison.OrdinalIgnoreCase)))
            {
                Error(result, sheet.Name, station.HeaderRow, 0, $"Device name '{device}' already used by another station (same last IP octet).");
                return;
            }

            // A purchase bundle as head: the head module is its first component, the rest are added below.
            string headMlfb = station.HeadMlfb;
            IReadOnlyList<string> bundleParts = Array.Empty<string>();
            if (headMlfb.Length > 0 && options.Bundles.TryGetValue(headMlfb, out IReadOnlyList<string>? parts) && parts.Count > 0)
            {
                headMlfb = parts[0];
                bundleParts = parts.Skip(1).ToList();
                result.Info.Add($"{station.Cabinet}: bundle {station.HeadMlfb} = {string.Join(" + ", parts)}.");
            }

            string headKey = headMlfb.Length == 0
                ? string.Empty
                : catalog.Resolve(headMlfb, CatalogItemRole.Root, result, sheet.Name, station.HeaderRow,
                    headMlfb == station.HeadMlfb ? $"Station '{station.Cabinet}' head" : $"Station '{station.Cabinet}' head (bundle {station.HeadMlfb})");
            doc.Devices.Add(new DeviceSpec
            {
                DeviceName = device,
                TypeKey = headKey,
                Comment = station.Cabinet,
            });
            if (headKey.Length > 0)
                doc.Modules.Add(new ModuleSpec { Device = device, ModuleName = device, Slot = 0, TypeKey = catalog.HeadModuleKey(headKey), Comment = "Root" });

            // Order numbers after the head on its row (server module, BusAdapter): as bundle parts.
            List<string> extraParts = station.ExtraMlfbs
                .Where(p => !bundleParts.Any(b => Compact(b) == Compact(p)))
                .ToList();
            if (extraParts.Count > 0)
                bundleParts = bundleParts.Concat(extraParts).ToList();

            // Bus adapter: from the bundle / header row, or named in the head text ("IM 155-6 PN HF + BA 2xRJ45")
            bool bundleHasBusAdapter = bundleParts.Any(IsBusAdapter);
            foreach (string part in bundleParts.Where(IsBusAdapter).Take(1))
            {
                string key = catalog.Resolve(part, CatalogItemRole.Module, result, sheet.Name, station.HeaderRow, $"BusAdapter (bundle {station.HeadMlfb})");
                if (key.Length > 0)
                    doc.Modules.Add(new ModuleSpec { Device = device, ModuleName = "BA 2xRJ45", TypeKey = key, Comment = "BA 2xRJ45" });
            }
            if (!bundleHasBusAdapter && station.HeadText.IndexOf("BA 2xRJ45", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string baKey = catalog.Resolve("6ES7193-6AR00-0AA0", CatalogItemRole.Module, result, sheet.Name, station.HeaderRow, "BusAdapter BA 2xRJ45");
                if (baKey.Length > 0)
                    doc.Modules.Add(new ModuleSpec { Device = device, ModuleName = "BA 2xRJ45", TypeKey = baKey, Comment = "BA 2xRJ45" });
            }

            // Network
            if (station.Ip != null)
            {
                string ip = Ip(station.Ip);
                if (usedIps.TryGetValue(ip, out string? owner))
                    Error(result, sheet.Name, station.HeaderRow + 2, 4, $"IP {ip} of '{station.Cabinet}' is already used by '{owner}'.");
                else
                    usedIps[ip] = station.Cabinet;
                if (field?.Ip != null && field.Mask != null && !SameSubnet(station.Ip, field.Ip, field.Mask))
                    Error(result, sheet.Name, station.HeaderRow + 2, 4,
                        $"IP {ip} of '{station.Cabinet}' is not in the CPU subnet {field.Subnet} ({Ip(field.Ip)}/{Ip(field.Mask)}).");
            }
            doc.Interfaces.Add(new InterfaceSpec
            {
                Device = device,
                InterfaceItem = "PROFINET interface",
                Subnet = field?.Subnet ?? string.Empty,
                IpAddress = Ip(station.Ip),
                SubnetMask = Ip(field?.Mask),
                PnDeviceName = station.Ip != null ? "pn" + station.Ip[3].ToString("00", CultureInfo.InvariantCulture) : device.ToLowerInvariant(),
                MasterIoSystem = PlcIoSystemName,
                MasterIoSystemNumber = PlcIoSystemNumber,
            });

            // Cards: slot = card number
            var orderedCards = station.Cards.OrderBy(c => c.Number).ToList();
            for (int i = 0; i < orderedCards.Count; i++)
            {
                if (orderedCards[i].Number != i + 1)
                {
                    Error(result, sheet.Name, orderedCards[i].Row, 0,
                        $"Card numbers are not consecutive: TARJETA {orderedCards[i].Number} where {i + 1} was expected.");
                    break;
                }
            }
            foreach (CardInfo card in orderedCards)
            {
                card.ModuleName = device + "_" + card.Number.ToString(CultureInfo.InvariantCulture);
                if (card.Mlfb.Length > 0)
                    card.TypeKey = catalog.Resolve(card.Mlfb, CatalogItemRole.Module, result, sheet.Name, card.Row, $"TARJETA {card.Number}");
                if (card.TypeKey.Length > 0)
                {
                    doc.Modules.Add(new ModuleSpec
                    {
                        Device = device,
                        ModuleName = card.ModuleName,
                        Slot = card.Number,
                        TypeKey = card.TypeKey,
                        Comment = catalog.Description(card.TypeKey),
                        // ET 200SP: the BaseUnit sets the potential group in TIA (light = new group).
                        BaseUnit = IsEt200Sp(station) ? TiaOrderNumber(card.BaseUnitMlfb) : null,
                    });
                }
                if (card.BaseUnitMlfb.Length == 0 && !card.Mlfb.StartsWith("6ES7148", StringComparison.OrdinalIgnoreCase))
                    Warning(result, sheet.Name, card.Row, 0, $"TARJETA {card.Number}: no BaseUnit order number.");
            }
            CheckPotentialGroups(station, orderedCards, result);

            // Other bundle parts (server module) after the last card.
            int nextSlot = (orderedCards.Count == 0 ? 0 : orderedCards.Max(c => c.Number)) + 1;
            foreach (string part in bundleParts.Where(p => !IsBusAdapter(p)))
            {
                string key = catalog.Resolve(part, CatalogItemRole.Module, result, sheet.Name, station.HeaderRow,
                    extraParts.Contains(part) ? $"Station '{station.Cabinet}' header module {part}" : $"Bundle {station.HeadMlfb} part");
                if (key.Length == 0)
                    continue;
                bool server = Compact(part).StartsWith("6ES71936PA", StringComparison.Ordinal);
                doc.Modules.Add(new ModuleSpec
                {
                    Device = device,
                    ModuleName = server ? "Server module_1" : key + "_1",
                    Slot = nextSlot++,
                    TypeKey = key,
                    Comment = server ? "Server module" : catalog.Description(key),
                });
            }

            // Signals
            int signalCount = 0, skipped = 0;
            CardInfo? currentCard = null;
            int end = NextStationRow(sheet, station.HeaderRow);
            for (int r = station.HeaderRow + 1; r < end; r++)
            {
                CardInfo? cardHere = orderedCards.FirstOrDefault(c => c.Row == r);
                if (cardHere != null)
                {
                    currentCard = cardHere;
                    continue;
                }
                string io = sheet.Cell(r, 0).Trim().ToUpperInvariant();
                if (io != "I" && io != "Q" && io != "E" && io != "A")
                    continue;
                string symbol = sheet.Cell(r, 3).Trim();
                string plcAddress = sheet.Cell(r, 4).Trim();
                string comment = sheet.Cell(r, 6).Trim();
                if (symbol.Length == 0 && plcAddress.Length == 0)
                    continue;

                if (IoLinkMaster(station) is IoLinkMasterInfo master && RangeAddressRegex.IsMatch(plcAddress))
                {
                    if (AddIoLinkPort(station, master, r, symbol, plcAddress, comment, io, plcName, usedTags, usedAddresses, result))
                        signalCount++;
                    continue;
                }

                Match bit = BitAddressRegex.Match(plcAddress);
                if (!bit.Success)
                {
                    // Not a PLC bit: IO-Link ranges, safety relay bytes, signals wired to drives.
                    skipped++;
                    if (RangeAddressRegex.IsMatch(plcAddress) || ByteAddressRegex.IsMatch(plcAddress))
                        continue;
                    if (plcAddress.Length > 0)
                        Warning(result, sheet.Name, r, 4, $"'{symbol}': address '{plcAddress}' not understood; not imported.");
                    continue;
                }

                string area = Area(bit.Groups[1].Value);
                int byteNo = int.Parse(bit.Groups[2].Value, CultureInfo.InvariantCulture);
                int bitNo = int.Parse(bit.Groups[3].Value, CultureInfo.InvariantCulture);
                string address = $"%{area}{byteNo}.{bitNo}";

                if (Area(io) != area)
                    Error(result, sheet.Name, r, 0, $"'{symbol}': column E/S says {io} but the address is {plcAddress}.");
                string label = sheet.Cell(r, 5).Trim();
                if (station.Ip != null && label.Length > 0 && !label.Equals(symbol, StringComparison.OrdinalIgnoreCase))
                {
                    string expected = station.Ip[3].ToString(CultureInfo.InvariantCulture) + area + byteNo + "." + bitNo;
                    if (!label.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        Warning(result, sheet.Name, r, 5, $"'{symbol}': label '{label}' does not match '{expected}' (station .{station.Ip[3]}, {area}{byteNo}.{bitNo}).");
                }
                if (currentCard == null)
                {
                    Error(result, sheet.Name, r, 3, $"'{symbol}': signal before the first TARJETA.");
                    continue;
                }
                if (area == "I") currentCard.HasInputs = true; else currentCard.HasOutputs = true;
                if (!CardCovers(currentCard, area, byteNo))
                    Error(result, sheet.Name, r, 4, $"'{symbol}' {address} is outside the bytes of TARJETA {currentCard.Number}.");

                if (symbol.Length == 0)
                {
                    // Unused channel ("NO USE"): no tag.
                    skipped++;
                    if (comment.IndexOf("NO USE", StringComparison.OrdinalIgnoreCase) < 0)
                        Warning(result, sheet.Name, r, 3, $"{address}: no symbol; not imported.");
                    continue;
                }
                if (symbol.IndexOf('"') >= 0)
                {
                    Error(result, sheet.Name, r, 3, $"Invalid symbol '{symbol}' at {address}.");
                    continue;
                }
                // Tag name: area prefix "I_" (%I) or "Q_" (%Q), unless the symbol already has it.
                string prefix = area + "_";
                string tagName = symbol.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? symbol : prefix + symbol;
                string where = $"{sheet.Name}!{RowRef(r)}";
                if (usedTags.TryGetValue(tagName, out string? firstTag))
                {
                    Error(result, sheet.Name, r, 3, $"Tag '{tagName}' (symbol '{symbol}') already used at {firstTag}.");
                    continue;
                }
                if (usedAddresses.TryGetValue(address, out string? firstAddress))
                {
                    Error(result, sheet.Name, r, 4, $"Address {address} of '{symbol}' already used at {firstAddress}.");
                    continue;
                }
                usedTags[tagName] = where;
                usedAddresses[address] = where;

                doc.IoTags.Add(new IoTagSpec
                {
                    Device = plcName,
                    IoDevice = device,
                    ModuleName = currentCard.ModuleName,
                    Name = tagName,
                    Type = "Bool",
                    Address = address,
                    TagTable = device,
                    Comment = comment,
                });
                signalCount++;
            }

            // Module addresses: start from the workbook, length = the module's real size when known.
            int Size(CardInfo card, string area, int workbookBytes)
            {
                // The AML's TypeIdentifier has no "/V1.0" version (the catalog's has one).
                string id = catalog.Identifier(card.TypeKey);
                int slash = id.LastIndexOf("/V", StringComparison.OrdinalIgnoreCase);
                if (id.Length == 0
                    || (!options.ModuleSizes.TryGetValue(id, out var real)
                        && !(slash > 0 && options.ModuleSizes.TryGetValue(id.Substring(0, slash), out real))))
                    return workbookBytes;
                int bytes = area == "I" ? real.InputBytes : real.OutputBytes;
                if (bytes <= 0)
                    return workbookBytes;
                if (bytes != workbookBytes)
                {
                    result.Info.Add($"{station.Cabinet} TARJETA {card.Number}: {area} {bytes} byte(s) (module size), the workbook lists {workbookBytes}.");
                }
                return bytes;
            }
            foreach (CardInfo card in orderedCards)
            {
                if (card.TypeKey.Length == 0)
                    continue;
                if (card.InStart.HasValue)
                    AddAddress(doc, device, card, "I", card.InStart.Value, Size(card, "I", card.InBytes));
                if (card.OutStart.HasValue)
                    AddAddress(doc, device, card, "Q", card.OutStart.Value, Size(card, "Q", card.OutBytes));
                if (card.PlainStart.HasValue && !card.InStart.HasValue && !card.OutStart.HasValue)
                {
                    string area = card.HasOutputs && !card.HasInputs ? "Q"
                        : card.HasInputs && !card.HasOutputs ? "I"
                        : DirectionFromType(card.TypeKey);
                    if (area.Length == 0)
                        Warning(result, sheet.Name, card.Row, 1, $"TARJETA {card.Number}: cannot tell input or output (no signals); address not set.");
                    else
                        AddAddress(doc, device, card, area, card.PlainStart.Value, Size(card, area, card.PlainBytes));
                }
            }

            result.Info.Add($"{station.Cabinet} → {device} ({Ip(station.Ip)}): {orderedCards.Count} card(s), {signalCount} tag(s)"
                + (skipped > 0 ? $", {skipped} row(s) without a PLC bit address skipped" : string.Empty) + ".");
        }

        /// <summary>
        /// ET200SP: the first card must open a potential group (light BaseUnit, ...-0DA0 / D variants).
        /// </summary>
        private static bool IsEt200Sp(Station station) =>
            station.HeadMlfb.StartsWith("6ES7155-6", StringComparison.OrdinalIgnoreCase);

        /// <summary>Order number as TIA writes it: "6ES7193-6BP00-0DA0" → "6ES7 193-6BP00-0DA0"; null if not 16 characters.</summary>
        internal static string? TiaOrderNumber(string mlfb)
        {
            string c = Compact(mlfb);
            return c.Length == 16
                ? $"{c.Substring(0, 4)} {c.Substring(4, 3)}-{c.Substring(7, 5)}-{c.Substring(12, 4)}"
                : null;
        }

        private static void CheckPotentialGroups(Station station, List<CardInfo> cards, Result result)
        {
            if (!IsEt200Sp(station))
                return;
            CardInfo? first = cards.FirstOrDefault();
            if (first != null && first.BaseUnitMlfb.Length > 0 && IsDarkBaseUnit(first.BaseUnitMlfb))
                Error(result, station.Sheet.Name, first.Row, 0,
                    $"TARJETA {first.Number}: the first card of an ET200SP needs a light BaseUnit (new potential group), not {first.BaseUnitMlfb}.");
        }

        /// <summary>Dark BaseUnit = continues the potential group of the left module (…-0BA0, …-0BF0 for F-RQ).</summary>
        internal static bool IsDarkBaseUnit(string mlfb)
        {
            string tail = mlfb.Length >= 4 ? mlfb.Substring(mlfb.Length - 4) : mlfb;
            return tail.StartsWith("0B", StringComparison.OrdinalIgnoreCase);
        }

        internal sealed class AxisAddress
        {
            public string Device = string.Empty;
            public string ModuleName = string.Empty;
            public string SubModuleName = string.Empty;
            public bool Safety;
            public bool Kit;
            public string TypeIdentifier = string.Empty;
            public int InputBytes;
            public int OutputBytes;
        }

        /// <summary>
        /// Gives the axis modules fixed addresses: process data from <see cref="Options.AxisAddressStart"/>,
        /// PROFIsafe modules from <see cref="Options.SafetyAddressStart"/>. Each module gets the first byte
        /// from the start where both its input and its output range are free (input = output start);
        /// ranges of the stations and of the modules placed before are skipped.
        /// </summary>
        private static void AssignAxisAddresses(Options options, Result result)
        {
            var doc = result.Document;
            var used = new Dictionary<string, List<(int Start, int End)>>
            {
                ["I"] = new List<(int, int)>(),
                ["Q"] = new List<(int, int)>(),
            };
            foreach (ModuleAddressSpec a in doc.ModuleAddresses)
            {
                if (used.TryGetValue(a.IoType, out var list))
                    list.Add((a.StartAddress, a.StartAddress + Math.Max(1, (a.Length + 7) / 8) - 1));
            }

            bool Free(string area, int start, int bytes) =>
                bytes <= 0 || !used[area].Any(r => start <= r.End && r.Start <= start + bytes - 1);

            void Place(IEnumerable<AxisAddress> modules, int? first, string what)
            {
                if (first == null)
                    return;
                int next = first.Value, low = int.MaxValue, high = -1, skipped = 0, count = 0;
                foreach (AxisAddress m in modules)
                {
                    int start = next;
                    while (!Free("I", start, m.InputBytes) || !Free("Q", start, m.OutputBytes))
                        start++;
                    if (start != next)
                        skipped++;
                    if (m.InputBytes > 0)
                    {
                        used["I"].Add((start, start + m.InputBytes - 1));
                        doc.ModuleAddresses.Add(new ModuleAddressSpec { Device = m.Device, ModuleName = m.ModuleName, SubModuleName = m.SubModuleName, TypeIdentifier = m.TypeIdentifier, IoType = "I", StartAddress = start, Length = m.InputBytes * 8 });
                    }
                    if (m.OutputBytes > 0)
                    {
                        used["Q"].Add((start, start + m.OutputBytes - 1));
                        doc.ModuleAddresses.Add(new ModuleAddressSpec { Device = m.Device, ModuleName = m.ModuleName, SubModuleName = m.SubModuleName, TypeIdentifier = m.TypeIdentifier, IoType = "Q", StartAddress = start, Length = m.OutputBytes * 8 });
                    }
                    int size = Math.Max(m.InputBytes, m.OutputBytes);
                    low = Math.Min(low, start);
                    high = Math.Max(high, start + size - 1);
                    next = start + size;
                    count++;
                }
                if (count > 0)
                    result.Info.Add($"{what}: {count} module(s) at bytes {low}..{high} (from {first.Value}"
                        + (skipped > 0 ? $", {skipped} moved past ranges already in use" : string.Empty) + ").");
            }

            Place(result.PendingAxisAddresses.Where(m => !m.Safety && !m.Kit), options.AxisAddressStart, "Axis process data");
            Place(result.PendingAxisAddresses.Where(m => m.Safety), options.SafetyAddressStart, "Axis safety modules");
            // Kit devices (robots): GSD submodules without module rows need their address rows, so they are
            // always placed (after the axes; from byte 0 when the axes are left to TIA).
            Place(result.PendingAxisAddresses.Where(m => m.Kit), options.AxisAddressStart ?? 0, "Kit device I/O");
        }

        /// <summary>Two modules whose I or Q ranges (real sizes) overlap: TIA would refuse one of them.</summary>
        private static void CheckAddressOverlaps(Result result)
        {
            foreach (var area in result.Document.ModuleAddresses.GroupBy(a => a.IoType))
            {
                var ranges = area
                    .Select(a => (a.Device, a.ModuleName, Start: a.StartAddress, End: a.StartAddress + Math.Max(1, (a.Length + 7) / 8) - 1))
                    .OrderBy(r => r.Start)
                    .ToList();
                for (int i = 1, widest = 0; i < ranges.Count; i++)
                {
                    var previous = ranges[widest];
                    var current = ranges[i];
                    if (current.Start <= previous.End)
                        Error(result, current.Device, 0, 0,
                            $"{area.Key}{current.Start}: '{current.ModuleName}' overlaps '{previous.Device}/{previous.ModuleName}' "
                            + $"({area.Key}{previous.Start}..{previous.End}, real module size).");
                    if (current.End > previous.End)
                        widest = i;
                }
            }
        }

        private static void AddAddress(GenerationDocument doc, string device, CardInfo card, string ioType, int start, int bytes)
        {
            doc.ModuleAddresses.Add(new ModuleAddressSpec
            {
                Device = device,
                ModuleName = card.ModuleName,
                SubModuleName = card.ModuleName,
                IoType = ioType,
                StartAddress = start,
                Length = Math.Max(1, bytes) * 8,
            });
        }

        /// <summary>IO-Link master heads: built-in port module name, port count and TIA's default port size.</summary>
        private sealed class IoLinkMasterInfo
        {
            public string Mlfb = string.Empty;
            public string ModuleName = string.Empty;
            public int Ports;
            public int InputBytes;
        }

        private static readonly IoLinkMasterInfo[] IoLinkMasters =
        {
            // ET 200eco PN IO-Link Master 4 IO-L 4xM12: ports Port_1..Port_4 of "4 IO-L", 3 input bytes each.
            new IoLinkMasterInfo { Mlfb = "6ES71486JD000AB0", ModuleName = "4 IO-L", Ports = 4, InputBytes = 3 },
        };

        private static IoLinkMasterInfo? IoLinkMaster(Station station)
        {
            string head = Compact(station.HeadMlfb);
            return IoLinkMasters.FirstOrDefault(m => head.StartsWith(m.Mlfb, StringComparison.Ordinal));
        }

        private static readonly Regex IoLinkPortRegex = new Regex(@"^\s*IO-?\s*Link\s*(?:port\s*)?(\d+)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// One IO-Link port row ("I100..102", column M "IO-Link 1"): the port's address from the workbook
        /// (length = TIA's port size) and a Word tag at the first byte when the row has a symbol.
        /// </summary>
        private static bool AddIoLinkPort(Station station, IoLinkMasterInfo master, int r, string symbol, string plcAddress,
            string comment, string io, string plcName, Dictionary<string, string> usedTags, Dictionary<string, string> usedAddresses, Result result)
        {
            Sheet sheet = station.Sheet;
            var doc = result.Document;
            string device = station.DeviceName;
            Match range = RangeAddressRegex.Match(plcAddress);
            string area = Area(range.Groups[1].Value);
            int start = int.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture);
            int last = int.Parse(range.Groups[3].Value, CultureInfo.InvariantCulture);
            if (Area(io) != area)
                Error(result, sheet.Name, r, 0, $"'{symbol}': column E/S says {io} but the address is {plcAddress}.");
            if (area != "I")
            {
                Error(result, sheet.Name, r, 4, $"IO-Link port {plcAddress}: only input ports are supported.");
                return false;
            }
            Match portMatch = IoLinkPortRegex.Match(sheet.Cell(r, 12));
            if (!portMatch.Success)
            {
                Error(result, sheet.Name, r, 12, $"IO-Link port {plcAddress}: column M must say 'IO-Link <port>' (1..{master.Ports}).");
                return false;
            }
            int port = int.Parse(portMatch.Groups[1].Value, CultureInfo.InvariantCulture);
            if (port < 1 || port > master.Ports)
            {
                Error(result, sheet.Name, r, 12, $"IO-Link port {port}: the master has ports 1..{master.Ports}.");
                return false;
            }
            string subModule = "Port_" + port.ToString(CultureInfo.InvariantCulture);
            if (doc.ModuleAddresses.Any(a => a.Device.Equals(device, StringComparison.OrdinalIgnoreCase)
                                            && a.SubModuleName.Equals(subModule, StringComparison.OrdinalIgnoreCase)))
            {
                Error(result, sheet.Name, r, 12, $"IO-Link port {port} of '{station.Cabinet}' appears twice.");
                return false;
            }
            int bytes = last - start + 1;
            if (bytes != master.InputBytes)
                result.Info.Add($"{station.Cabinet} IO-Link port {port}: {master.InputBytes} byte(s) (TIA port size), the workbook lists {bytes}.");
            doc.ModuleAddresses.Add(new ModuleAddressSpec
            {
                Device = device,
                ModuleName = master.ModuleName,
                SubModuleName = subModule,
                IoType = area,
                StartAddress = start,
                Length = master.InputBytes * 8,
            });

            if (symbol.Length == 0 || symbol.IndexOf('*') >= 0)
            {
                Warning(result, sheet.Name, r, 3, $"IO-Link port {port} ({plcAddress}): no symbol ('{symbol}'); address set, no tag.");
                return false;
            }
            if (symbol.IndexOf('"') >= 0)
            {
                Error(result, sheet.Name, r, 3, $"Invalid symbol '{symbol}' at {plcAddress}.");
                return false;
            }
            string tagName = symbol.StartsWith(area + "_", StringComparison.OrdinalIgnoreCase) ? symbol : area + "_" + symbol;
            string address = $"%{area}W{start}";
            string where = $"{sheet.Name}!{RowRef(r)}";
            if (usedTags.TryGetValue(tagName, out string? firstTag))
            {
                Error(result, sheet.Name, r, 3, $"Tag '{tagName}' (symbol '{symbol}') already used at {firstTag}.");
                return false;
            }
            if (usedAddresses.TryGetValue(address, out string? firstAddress))
            {
                Error(result, sheet.Name, r, 4, $"Address {address} of '{symbol}' already used at {firstAddress}.");
                return false;
            }
            usedTags[tagName] = where;
            usedAddresses[address] = where;
            doc.IoTags.Add(new IoTagSpec
            {
                Device = plcName,
                IoDevice = device,
                ModuleName = master.ModuleName,
                SubModuleName = subModule,
                Name = tagName,
                Type = "Word",
                Address = address,
                TagTable = device,
                Comment = comment,
            });
            return true;
        }

        private static bool CardCovers(CardInfo card, string area, int byteNo)
        {
            if (area == "I" && card.InStart.HasValue)
                return byteNo >= card.InStart && byteNo < card.InStart + Math.Max(1, card.InBytes);
            if (area == "Q" && card.OutStart.HasValue)
                return byteNo >= card.OutStart && byteNo < card.OutStart + Math.Max(1, card.OutBytes);
            if (card.PlainStart.HasValue)
                return byteNo >= card.PlainStart && byteNo < card.PlainStart + Math.Max(1, card.PlainBytes);
            return true;
        }

        private static string DirectionFromType(string typeKey)
        {
            string key = typeKey.ToUpperInvariant();
            if (key.StartsWith("DI", StringComparison.Ordinal) || key.StartsWith("AI", StringComparison.Ordinal)) return "I";
            if (key.StartsWith("DQ", StringComparison.Ordinal) || key.StartsWith("AQ", StringComparison.Ordinal)) return "Q";
            return string.Empty;
        }

        // ------------------------------------------------------------------ SEW drives

        private static void ReadDrives(
            List<Sheet> sheets,
            string plcName,
            CpuInterface? field,
            CatalogIndex catalog,
            Options options,
            Dictionary<string, string> usedIps,
            Result result)
        {
            Sheet? motors = sheets.FirstOrDefault(s => s.Name.Trim().Equals("MOTORS", StringComparison.OrdinalIgnoreCase));
            if (motors == null)
                return;

            // Header row: "V/F-SERVO", "MODELO", "TARJETA BUS"
            int header = -1, nameCol = -1, modelCol = -1, busCol = -1;
            for (int r = 0; r < motors.Rows.Length && header < 0; r++)
            {
                for (int c = 0; c < motors.Width(r); c++)
                {
                    string v = motors.Cell(r, c).Trim().ToUpperInvariant();
                    if (v == "V/F-SERVO") nameCol = c;
                    else if (v == "MODELO" && modelCol < 0) modelCol = c;
                    else if (v == "TARJETA BUS") busCol = c;
                }
                if (nameCol >= 0 && modelCol >= 0 && busCol >= 0)
                    header = r;
                else
                    nameCol = modelCol = busCol = -1;
            }
            if (header < 0)
            {
                Warning(result, motors.Name, 0, 0, "MOTORS: header with V/F-SERVO, MODELO and TARJETA BUS not found; drives not imported.");
                return;
            }

            var axes = new List<Axis>();
            for (int r = header + 1; r < motors.Rows.Length; r++)
            {
                string drive = motors.Cell(r, nameCol).Trim();
                string model = motors.Cell(r, modelCol).Trim();
                string bus = motors.Cell(r, busCol).Trim();
                if (drive.Length == 0 || drive == "0" || model.Length == 0 || model == "0")
                    continue;
                if (model.IndexOf("SEW", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                Match m = AxisBusRegex.Match(bus);
                if (!m.Success)
                {
                    Error(result, motors.Name, r, busCol, $"Drive '{drive}': TARJETA BUS '{bus}' not understood (expected \"1_Controladora UHX65A_9\").");
                    continue;
                }
                Match family = Regex.Match(model, @"\b(M[A-Z]X\d{2}[A-Z])-", RegexOptions.IgnoreCase);
                var axis = new Axis
                {
                    DriveName = drive,
                    Model = model,
                    Family = family.Success ? family.Groups[1].Value.ToUpperInvariant() : string.Empty,
                    HasSafety = Regex.IsMatch(model, @"CSB", RegexOptions.IgnoreCase),
                    Controller = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    ControllerModel = m.Groups[2].Value.ToUpperInvariant(),
                    Index = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                    Row = r,
                };
                if (axis.Family.Length == 0 || !options.AxisWords.ContainsKey(axis.Family))
                    Error(result, motors.Name, r, modelCol, $"Drive '{drive}': model '{model}' has no known process-data size (known: {string.Join(", ", options.AxisWords.Keys)}).");
                axes.Add(axis);
            }
            if (axes.Count == 0)
                return;

            // Controller names from SEW COM ("CABECERA 1" + "122PN"), chain order for checking.
            var controllerNames = new Dictionary<int, string>();
            var chains = new Dictionary<int, List<(string Name, int Row)>>();
            Sheet? sewCom = sheets.FirstOrDefault(s => s.Name.Trim().Equals("SEW COM", StringComparison.OrdinalIgnoreCase));
            if (sewCom != null)
                ReadSewCom(sewCom, controllerNames, chains);
            else
                Warning(result, motors.Name, header, 0, "Sheet 'SEW COM' not found: controller names and IPs cannot be read.");

            foreach (var group in axes.GroupBy(a => a.Controller).OrderBy(g => g.Key))
            {
                List<Axis> list = group.OrderBy(a => a.Index).ToList();
                string model = list[0].ControllerModel;
                foreach (Axis other in list.Where(a => !a.ControllerModel.Equals(model, StringComparison.OrdinalIgnoreCase)))
                    Error(result, motors.Name, other.Row, busCol, $"Drive '{other.DriveName}': controller {group.Key} is {model} in other rows, {other.ControllerModel} here.");
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Index != i + 1)
                    {
                        Error(result, motors.Name, list[i].Row, busCol, $"Controller {group.Key}: axis numbers not consecutive ({list[i].DriveName} is _{list[i].Index}, expected _{i + 1}).");
                        break;
                    }
                }

                if (!controllerNames.TryGetValue(group.Key, out string? controllerName))
                {
                    Error(result, motors.Name, list[0].Row, busCol, $"Controller {group.Key} ({model}): no \"CABECERA {group.Key}\" in SEW COM.");
                    controllerName = "MC" + group.Key.ToString(CultureInfo.InvariantCulture);
                }
                if (chains.TryGetValue(group.Key, out var chain))
                    CheckChain(sewCom!, controllerName, chain, list, result);

                AddController(controllerName, model, list, plcName, field, catalog, options, usedIps, motors.Name, busCol, result);
            }
        }

        private static void ReadSewCom(Sheet sheet, Dictionary<int, string> names, Dictionary<int, List<(string, int)>> chains)
        {
            for (int r = 0; r < sheet.Rows.Length; r++)
            {
                for (int c = 0; c < sheet.Width(r); c++)
                {
                    Match m = ControllerHeaderRegex.Match(sheet.Cell(r, c));
                    if (!m.Success)
                        continue;
                    int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    string name = sheet.Cell(r, c + 1).Trim();
                    if (name.Length > 0)
                        names[n] = name;

                    // Chain: rows below with "Nº | IN | OUT" starting at the same column.
                    var chain = new List<(string, int)>();
                    for (int rr = r + 2; rr < sheet.Rows.Length; rr++)
                    {
                        if (Int(sheet.Cell(rr, c)) == null)
                        {
                            if (chain.Count > 0) break;
                            continue;
                        }
                        string outName = sheet.Cell(rr, c + 2).Trim();
                        if (outName.Length > 0 && outName != "0")
                            chain.Add((outName, rr));
                    }
                    chains[n] = chain;
                }
            }
        }

        private static void CheckChain(Sheet sewCom, string controller, List<(string Name, int Row)> chain, List<Axis> axes, Result result)
        {
            var axisDrives = axes.Select(a => a.DriveName).ToList();
            // SEW COM names the motor (M7_DC); MOTORS names the drive (UM7_DC).
            var chainDrives = chain.Select(c => "U" + c.Name).ToList();
            for (int i = 0; i < Math.Max(axisDrives.Count, chainDrives.Count); i++)
            {
                string a = i < axisDrives.Count ? axisDrives[i] : "(none)";
                string b = i < chainDrives.Count ? chainDrives[i] : "(none)";
                if (!a.Equals(b, StringComparison.OrdinalIgnoreCase))
                {
                    int row = i < chain.Count ? chain[i].Row : 0;
                    Warning(result, sewCom.Name, row, 0, $"{controller}: cable order position {i + 1} is {b}, MOTORS axis {i + 1} is {a}.");
                    return;
                }
            }
        }

        /// <summary>
        /// The reference layout of a controller head: by its exact identifier, else the only reference
        /// controller of the same GSDML file. The catalog may store the DAP id differently from the AML
        /// (UHX65: "…/DAP/SEW MOVI-C CONTROLLER" in the catalog, "…/DAP/SEW MOVI-C CONTROLLER6" in the AML).
        /// </summary>
        internal static MoviCControllerProfile? FindControllerProfile(IDictionary<string, MoviCControllerProfile> profiles, string headIdentifier)
        {
            if (profiles.TryGetValue(headIdentifier, out MoviCControllerProfile? exact))
                return exact;
            string file = GsdAmlLibrary.GsdFile(headIdentifier);
            List<MoviCControllerProfile> sameFile = profiles.Values
                .Where(p => string.Equals(GsdAmlLibrary.GsdFile(p.HeadIdentifier), file, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return sameFile.Count == 1 ? sameFile[0] : null;
        }

        private static void AddController(
            string name,
            string model,
            List<Axis> axes,
            string plcName,
            CpuInterface? field,
            CatalogIndex catalog,
            Options options,
            Dictionary<string, string> usedIps,
            string sheet,
            int busCol,
            Result result)
        {
            var doc = result.Document;
            CatalogEntry? head = catalog.FindGsdHead(model);
            if (head == null)
            {
                Error(result, sheet, axes[0].Row, busCol, $"Controller {name}: type {model} not in the catalog (a MOVI-C controller GSD type whose name starts with {ControllerPrefix(model)}).");
                return;
            }
            catalog.MarkUsed(head);
            doc.Devices.Add(new DeviceSpec { DeviceName = name, TypeKey = head.TypeKey, Comment = model });

            // IP: last octet = the number in the name (122PN → .122) on the CPU field subnet.
            Match number = Regex.Match(name, @"\d+");
            int[]? ip = null;
            if (field?.Ip != null && number.Success && int.TryParse(number.Value, out int octet) && octet > 0 && octet < 255)
            {
                ip = new[] { field.Ip[0], field.Ip[1], field.Ip[2], octet };
                string text = Ip(ip);
                if (usedIps.TryGetValue(text, out string? owner))
                    Error(result, sheet, axes[0].Row, busCol, $"Controller {name}: IP {text} already used by '{owner}'.");
                else
                    usedIps[text] = name;
                result.Info.Add($"Controller {name}: IP {text} taken from its name (not in the workbook).");
            }
            else
            {
                Warning(result, sheet, axes[0].Row, busCol, $"Controller {name}: no IP (name without a number).");
            }
            doc.Interfaces.Add(new InterfaceSpec
            {
                Device = name,
                InterfaceItem = "PN-IO",
                Subnet = field?.Subnet ?? string.Empty,
                IpAddress = Ip(ip),
                SubnetMask = Ip(field?.Mask),
                PnDeviceName = name.ToLowerInvariant(),
                MasterIoSystem = PlcIoSystemName,
                MasterIoSystemNumber = PlcIoSystemNumber,
            });

            MoviCControllerProfile? profile = FindControllerProfile(options.Controllers, head.Identifier);
            if (profile == null)
            {
                Error(result, sheet, axes[0].Row, busCol,
                    $"Controller {name} ({head.TypeKey}): no reference device in the AML (needed for its slot layout and module types).");
                return;
            }

            int safetySlots = 0;
            foreach (Axis axis in axes)
            {
                if (!options.AxisWords.TryGetValue(axis.Family, out int words))
                    continue;
                CatalogEntry pd = catalog.GsdModule(head, profile.PdIdentifier(words), $"{head.TypeKey}_{words:00}PD",
                    $"Module I/O ({words:00} words)");
                doc.Modules.Add(new ModuleSpec
                {
                    Device = name,
                    ModuleName = axis.DriveName,
                    Slot = profile.FirstPdSlot + axis.Index - 1,
                    TypeKey = pd.TypeKey,
                    Comment = axis.Model,
                });
                result.PendingAxisAddresses.Add(new AxisAddress
                {
                    Device = name,
                    ModuleName = axis.DriveName,
                    SubModuleName = $"Module I/O ({words:00} words)",
                    InputBytes = words * 2,
                    OutputBytes = words * 2,
                });
                if (!axis.HasSafety)
                    continue;
                safetySlots++;
                if (profile.SafetyIdentifier.Length == 0)
                {
                    Error(result, sheet, axis.Row, 0, $"Controller {name}: the reference device has no safety module, '{axis.DriveName}' (CSB) gets none.");
                    continue;
                }
                if (safetySlots > profile.SafetySlots)
                {
                    Error(result, sheet, axis.Row, 0, $"Controller {name}: more than {profile.SafetySlots} axes with CSB; '{axis.DriveName}' gets no safety module.");
                    continue;
                }
                CatalogEntry fs = catalog.GsdModule(head, profile.SafetyIdentifier, $"{head.TypeKey}_FS", "F-Module I/O (4/3 Byte)");
                doc.Modules.Add(new ModuleSpec
                {
                    Device = name,
                    ModuleName = "F-" + axis.DriveName,
                    Slot = safetySlots,
                    TypeKey = fs.TypeKey,
                    Comment = "Safety " + axis.DriveName,
                });
                if (options.SafetyAddressStart != null && profile.SafetyInputBytes + profile.SafetyOutputBytes == 0)
                {
                    Warning(result, sheet, axis.Row, 0, $"Controller {name}: the reference safety module has no addresses; 'F-{axis.DriveName}' is left to TIA.");
                    continue;
                }
                result.PendingAxisAddresses.Add(new AxisAddress
                {
                    Device = name,
                    ModuleName = "F-" + axis.DriveName,
                    SubModuleName = "F-" + axis.DriveName,
                    Safety = true,
                    InputBytes = profile.SafetyInputBytes,
                    OutputBytes = profile.SafetyOutputBytes,
                });
            }
            result.Info.Add($"Controller {name} ({model}): {axes.Count} axis module(s) from slot {profile.FirstPdSlot}, "
                + $"{Math.Min(safetySlots, profile.SafetySlots)} safety module(s).");
        }

        // ------------------------------------------------------------------ kit devices (robots)

        /// <summary>
        /// A sheet without stations or CPU whose first rows name a catalog kit (e.g. "R-30iB Plus
        /// A05B-2600-S536") is one device of that kit: the device name is the nearest text to the left of
        /// the kit name, the IP comes from a "DIRECCIÓN:" row (4 octets after it). The kit's allowed GSD
        /// modules are added <see cref="Options.KitModuleCounts"/> times ("DIO 1024_1" ...).
        /// </summary>
        private static void ReadKitDevices(
            List<Sheet> sheets,
            string plcName,
            CpuInterface? field,
            CatalogIndex catalog,
            Options options,
            Dictionary<string, string> usedIps,
            Dictionary<string, string> usedTags,
            Dictionary<string, string> usedAddresses,
            Result result)
        {
            List<KitDefinition> kits = options.Kits.Where(k => Collapse(k.Name).Length >= 6).ToList();
            foreach (Sheet sheet in sheets)
            {
                bool hasStations = Enumerable.Range(0, sheet.Rows.Length).Any(r =>
                    sheet.Cell(r, 0).Trim().Equals("CPU", StringComparison.OrdinalIgnoreCase)
                    || (RowContains(sheet, r, "CABECERA") && FindMlfb(sheet, r) != null));
                if (hasStations)
                    continue;
                bool found = false;
                for (int r = 0; r < Math.Min(sheet.Rows.Length, 10) && !found; r++)
                {
                    for (int c = 0; c < sheet.Width(r) && !found; c++)
                    {
                        string text = Collapse(sheet.Cell(r, c));
                        if (text.Length == 0)
                            continue;
                        KitDefinition? kit = kits.FirstOrDefault(k => text.IndexOf(Collapse(k.Name), StringComparison.OrdinalIgnoreCase) >= 0);
                        if (kit == null)
                            continue;
                        found = true;
                        AddKitDevice(sheet, r, c, kit, plcName, field, catalog, options, usedIps, usedTags, usedAddresses, result);
                    }
                }

                // A sheet with a "DIRECCIÓN:" row but no kit name is a device (robot) the catalog cannot
                // build: say so instead of leaving it out silently (e.g. a catalog rebuilt without its kits).
                if (!found)
                {
                    for (int r = 0; r < sheet.Rows.Length && !found; r++)
                    {
                        for (int c = 0; c < sheet.Width(r) && !found; c++)
                        {
                            if (!sheet.Cell(r, c).Trim().ToUpperInvariant().StartsWith("DIRECCI", StringComparison.Ordinal))
                                continue;
                            found = true;
                            Warning(result, sheet.Name, r, c, kits.Count == 0
                                ? "Sheet has a \"DIRECCIÓN:\" row but the catalog has no kits: this device (robot) is NOT imported. Add its kit to the catalog."
                                : "Sheet has a \"DIRECCIÓN:\" row but names no catalog kit: this device (robot) is NOT imported. " +
                                  $"Catalog kits: {string.Join(", ", kits.Select(k => k.Name))}.");
                        }
                    }
                }
            }
        }

        private static void AddKitDevice(
            Sheet sheet,
            int row,
            int kitCol,
            KitDefinition kit,
            string plcName,
            CpuInterface? field,
            CatalogIndex catalog,
            Options options,
            Dictionary<string, string> usedIps,
            Dictionary<string, string> usedTags,
            Dictionary<string, string> usedAddresses,
            Result result)
        {
            var doc = result.Document;
            string name = string.Empty;
            for (int c = kitCol - 1; c >= 0 && name.Length == 0; c--)
                name = sheet.Cell(row, c).Trim();
            if (name.Length == 0)
            {
                Error(result, sheet.Name, row, kitCol, $"Kit '{kit.Name}': no device name to the left of it.");
                return;
            }
            if (!Regex.IsMatch(name, @"^[A-Za-z0-9_\-\.]+$"))
            {
                Error(result, sheet.Name, row, kitCol - 1, $"Device name '{name}' must use letters, digits, '_', '-' or '.'.");
                return;
            }
            if (doc.Devices.Any(d => d.DeviceName.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                Error(result, sheet.Name, row, kitCol - 1, $"Device name '{name}' is already used (another sheet or station).");
                return;
            }
            if (sheet.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0)
                Warning(result, sheet.Name, row, kitCol - 1, $"Device name '{name}' is not part of the sheet name '{sheet.Name}'.");

            CatalogEntry? deviceType = catalog.ByKey(kit.DeviceTypeKey);
            if (deviceType == null)
            {
                Error(result, sheet.Name, row, kitCol, $"Kit '{kit.Name}': its device type {kit.DeviceTypeKey} is not in the catalog.");
                return;
            }
            catalog.MarkUsed(deviceType);

            // IP: "DIRECCIÓN:" followed by the 4 octets.
            int[]? ip = null;
            int ipRow = -1, ipCol = -1;
            for (int r = 0; r < sheet.Rows.Length && ipRow < 0; r++)
            {
                for (int c = 0; c < sheet.Width(r); c++)
                {
                    if (sheet.Cell(r, c).Trim().ToUpperInvariant().StartsWith("DIRECCI", StringComparison.Ordinal))
                    {
                        ipRow = r;
                        ipCol = c;
                        int first = c + 1;
                        while (first < sheet.Width(r) && sheet.Cell(r, first).Trim().Length == 0)
                            first++;
                        ip = Octets(sheet, r, first);
                        break;
                    }
                }
            }
            if (ipRow < 0)
                Error(result, sheet.Name, row, kitCol, $"Device '{name}': no \"DIRECCIÓN:\" row with its IP address.");
            else if (ip == null)
                Error(result, sheet.Name, ipRow, ipCol + 1, $"Device '{name}': invalid IP address.");
            else
            {
                string text = Ip(ip);
                if (usedIps.TryGetValue(text, out string? owner))
                    Error(result, sheet.Name, ipRow, ipCol + 1, $"IP {text} of '{name}' is already used by '{owner}'.");
                else
                    usedIps[text] = name;
                if (field?.Ip != null && field.Mask != null && !SameSubnet(ip, field.Ip, field.Mask))
                    Error(result, sheet.Name, ipRow, ipCol + 1,
                        $"IP {text} of '{name}' is not in the CPU subnet {field.Subnet} ({Ip(field.Ip)}/{Ip(field.Mask)}).");
            }

            doc.Devices.Add(new DeviceSpec
            {
                DeviceName = name,
                TypeKey = kit.DeviceTypeKey,
                Firmware = kit.Firmware,
                Comment = kit.DeviceComment,
                KitId = kit.Id,
            });

            // Fixed modules; the head module takes the device name (as a kit copy made in the editor).
            var modules = kit.Modules.Select(m => new ModuleSpec
            {
                Device = name,
                ModuleName = KitService.Expand(m.ModuleName, name),
                Slot = m.Slot,
                TypeKey = m.TypeKey,
                Comment = m.Comment,
            }).ToList();
            string? head = KitInstanceService.HeadModuleName(modules, kit.DeviceTypeKey);
            string Item(string moduleName) =>
                head != null && moduleName.Equals(head, StringComparison.OrdinalIgnoreCase) ? name : moduleName;
            foreach (ModuleSpec m in modules)
            {
                m.ModuleName = Item(m.ModuleName);
                CatalogEntry? type = catalog.ByKey(m.TypeKey);
                if (type == null)
                    Error(result, sheet.Name, row, kitCol, $"Kit '{kit.Name}': module type {m.TypeKey} is not in the catalog.");
                else
                    catalog.MarkUsed(type);
            }
            doc.Modules.AddRange(modules);

            // Interfaces: subnet / IO system from the kit; the first one gets the IP and PROFINET name.
            for (int i = 0; i < kit.Interfaces.Count; i++)
            {
                KitInterface ki = kit.Interfaces[i];
                if (ki.Subnet.Length > 0 && !doc.Subnets.Any(s => s.Name.Equals(ki.Subnet, StringComparison.OrdinalIgnoreCase)))
                    doc.Subnets.Add(new SubnetSpec { Name = ki.Subnet, SubnetType = "PN/IE" });
                doc.Interfaces.Add(new InterfaceSpec
                {
                    Device = name,
                    InterfaceItem = ki.InterfaceItem,
                    Subnet = ki.Subnet,
                    IpAddress = i == 0 ? Ip(ip) : string.Empty,
                    SubnetMask = ki.SubnetMask,
                    PnDeviceName = i == 0 ? name.ToLowerInvariant() : string.Empty,
                    MasterIoSystem = ki.MasterIoSystem,
                    MasterIoSystemNumber = ki.MasterIoSystem.Length > 0 ? PlcIoSystemNumber : (int?)null,
                });
            }

            // I/Q: the kit's fixed ranges and the allowed GSD modules. With a start byte in the sheet
            // ("PROFINET  2738") they follow each other from it (same byte for I and Q); without one they
            // are placed with the axes.
            int? sheetStart = KitSheetStart(sheet);
            int cursor = sheetStart ?? 0;
            var fixedRanges = new List<ModuleAddressSpec>();
            void Pending(string module, string subModule, List<KitAddress> ranges)
            {
                int inBytes = ranges.Where(a => a.IoType == "I").Sum(a => (a.LengthBits + 7) / 8);
                int outBytes = ranges.Where(a => a.IoType == "Q").Sum(a => (a.LengthBits + 7) / 8);
                if (sheetStart == null)
                {
                    result.PendingAxisAddresses.Add(new AxisAddress
                    {
                        Device = name,
                        ModuleName = module,
                        SubModuleName = subModule,
                        Kit = true,
                        TypeIdentifier = ranges[0].TypeIdentifier,
                        InputBytes = inBytes,
                        OutputBytes = outBytes,
                    });
                    return;
                }
                foreach ((string io, int bytes) in new[] { ("I", inBytes), ("Q", outBytes) })
                {
                    if (bytes <= 0)
                        continue;
                    var spec = new ModuleAddressSpec
                    {
                        Device = name,
                        ModuleName = module,
                        SubModuleName = subModule,
                        TypeIdentifier = ranges[0].TypeIdentifier,
                        IoType = io,
                        StartAddress = cursor,
                        Length = bytes * 8,
                    };
                    doc.ModuleAddresses.Add(spec);
                    fixedRanges.Add(spec);
                }
                cursor += Math.Max(inBytes, outBytes);
            }
            foreach (var g in kit.Addresses.GroupBy(a => (Item(KitService.Expand(a.ModuleName, name)), Item(KitService.Expand(a.SubModuleName, name)))))
                Pending(g.Key.Item1, g.Key.Item2, g.ToList());

            // GSD modules: the ones of the library device that generation will copy (same GSD file), else
            // KitModuleCounts copies of each allowed GSD module ("DIO 1024_1"...).
            string gsdFile = GsdAmlLibrary.GsdFile(deviceType.Identifier);
            GsdAmlDevice? library = options.GsdDevices.FirstOrDefault(d =>
                d.Identifier.Equals(deviceType.Identifier, StringComparison.OrdinalIgnoreCase))
                ?? options.GsdDevices.FirstOrDefault(d => GsdAmlLibrary.GsdFile(d.Identifier).Equals(gsdFile, StringComparison.OrdinalIgnoreCase));
            var added = new List<string>();
            foreach (KitModuleOption option in kit.AllowedModules)
            {
                if (!string.IsNullOrWhiteSpace(option.TypeKey))
                {
                    if (options.KitModuleCounts.TryGetValue(option.Name, out int c) && c > 0)
                        Warning(result, sheet.Name, row, kitCol, $"Device '{name}': module '{option.Name}' needs a slot; not added (add it in the editor).");
                    continue;
                }
                var subModules = option.Addresses.GroupBy(a => a.SubModuleName).ToList();
                List<string> moduleNames;
                if (library != null)
                {
                    moduleNames = library.Modules
                        .Where(m => subModules.All(g => m.SubModules.Any(s =>
                            s.Equals(KitService.Expand(g.Key, name).Replace(KitDefinition.ModulePlaceholder, m.Name), StringComparison.OrdinalIgnoreCase))))
                        .Select(m => m.Name)
                        .ToList();
                }
                else
                {
                    int count = options.KitModuleCounts.TryGetValue(option.Name, out int c) ? c : 0;
                    moduleNames = Enumerable.Range(1, Math.Max(0, count)).Select(n => $"{option.Name}_{n}").ToList();
                    if (count > 0)
                        Warning(result, sheet.Name, row, kitCol,
                            $"Device '{name}': no GSD library device of type {deviceType.TypeKey}; {count} × '{option.Name}' assumed (generation may not find them).");
                }
                foreach (string moduleName in moduleNames)
                    foreach (var g in subModules)
                        Pending(moduleName, KitService.Expand(g.Key, name).Replace(KitDefinition.ModulePlaceholder, moduleName), g.ToList());
                if (moduleNames.Count > 0)
                    added.Add($"{option.Name}: {string.Join(", ", moduleNames)}");
            }

            int signals = sheetStart != null ? ReadKitSignals(sheet, name, plcName, fixedRanges, usedTags, usedAddresses, result) : 0;
            result.Info.Add($"{sheet.Name} → {name} (kit {kit.Name}, {Ip(ip)})"
                + (added.Count > 0 ? ": " + string.Join(", ", added) : string.Empty)
                + (sheetStart != null ? $", I/Q from byte {sheetStart}..{cursor - 1}, {signals} tag(s)" : string.Empty) + ".");
        }

        /// <summary>First number after a "PROFINET" cell in the first rows of a kit sheet (the device's start byte).</summary>
        private static int? KitSheetStart(Sheet sheet)
        {
            for (int r = 0; r < Math.Min(sheet.Rows.Length, 20); r++)
            {
                for (int c = 0; c < sheet.Width(r); c++)
                {
                    if (!sheet.Cell(r, c).Trim().Equals("PROFINET", StringComparison.OrdinalIgnoreCase))
                        continue;
                    for (int cc = c + 1; cc < Math.Min(sheet.Width(r), c + 8); cc++)
                    {
                        string v = sheet.Cell(r, cc).Trim();
                        if (v.Length > 0)
                            return Int(v);
                    }
                }
            }
            return null;
        }

        private static readonly Regex RobotSignalRegex = new Regex(@"^\s*([A-Z]{2})\s*\[\s*(\d+)\s*\]\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Signals of a robot I/O map sheet: a header row with "INPUT" (robot inputs = PLC outputs %Q) and
        /// "OUTPUT" (robot outputs = PLC inputs %I); on each side the columns GROUP, INT, BYTE, Bit and
        /// DESCRIPCIÓN. A row with a description is one tag: a bit (UI[n] / DI n → Bool) at BYTE.Bit (the byte
        /// is written on the first bit of each byte), or a group (GROUP n with INT = first byte → Int).
        /// Names: Q_&lt;device&gt;_DI17, I_&lt;device&gt;_UO2, Q_&lt;device&gt;_GI4...; comment = the description.
        /// </summary>
        private static int ReadKitSignals(
            Sheet sheet,
            string device,
            string plcName,
            List<ModuleAddressSpec> ranges,
            Dictionary<string, string> usedTags,
            Dictionary<string, string> usedAddresses,
            Result result)
        {
            int header = -1, inCol = -1, outCol = -1;
            for (int r = 0; r < Math.Min(sheet.Rows.Length, 30) && header < 0; r++)
            {
                inCol = outCol = -1;
                for (int c = 0; c < sheet.Width(r); c++)
                {
                    string v = sheet.Cell(r, c).Trim().ToUpperInvariant();
                    if (v == "INPUT" && inCol < 0) inCol = c;
                    else if (v == "OUTPUT" && outCol < 0) outCol = c;
                }
                if (inCol >= 0 && outCol > inCol)
                    header = r;
            }
            if (header < 0)
            {
                Warning(result, sheet.Name, 0, 0, $"Device '{device}': no INPUT / OUTPUT header row; its signals are not imported.");
                return 0;
            }

            int Column(int from, int to, string label)
            {
                for (int c = from; c < to; c++)
                    if (sheet.Cell(header, c).Trim().ToUpperInvariant().StartsWith(label, StringComparison.Ordinal))
                        return c;
                return -1;
            }

            int count = 0;
            int width = Enumerable.Range(header, Math.Max(1, sheet.Rows.Length - header)).Max(r => sheet.Width(r));
            foreach ((int sideCol, int end, string area, string bitKind, string groupKind) in new[]
                     {
                         (inCol, outCol, "Q", "DI", "GI"),
                         (outCol, width, "I", "DO", "GO"),
                     })
            {
                int groupCol = Column(sideCol + 1, end, "GROUP"), intCol = Column(sideCol + 1, end, "INT"),
                    byteCol = Column(sideCol + 1, end, "BYTE"), bitCol = Column(sideCol + 1, end, "BIT"),
                    descCol = Column(sideCol + 1, end, "DESCRIPCI");
                if (byteCol < 0 || bitCol < 0 || descCol < 0)
                {
                    Warning(result, sheet.Name, header, sideCol, $"Device '{device}': no BYTE / Bit / DESCRIPCIÓN columns after '{sheet.Cell(header, sideCol).Trim()}'.");
                    continue;
                }

                int? lastByte = null;
                for (int r = header + 1; r < sheet.Rows.Length; r++)
                {
                    string desc = sheet.Cell(r, descCol).Trim();
                    int? group = groupCol >= 0 ? Int(sheet.Cell(r, groupCol)) : null;
                    int? groupByte = intCol >= 0 ? Int(sheet.Cell(r, intCol)) : null;
                    string tagName, address, type;
                    int firstByte, bytes;
                    if (group != null && groupByte != null)
                    {
                        if (desc.Length == 0)
                            continue;
                        tagName = $"{area}_{device}_{groupKind}{group}";
                        address = $"%{area}W{groupByte}";
                        type = "Int";
                        firstByte = groupByte.Value;
                        bytes = 2;
                    }
                    else
                    {
                        int? byteHere = Int(sheet.Cell(r, byteCol));
                        if (byteHere != null)
                            lastByte = byteHere;
                        int? bit = Int(sheet.Cell(r, bitCol));
                        if (desc.Length == 0 || bit == null || lastByte == null)
                            continue;
                        string id = sheet.Cell(r, sideCol).Trim();
                        Match named = RobotSignalRegex.Match(id);
                        int? number = Int(id);
                        string signal = named.Success ? named.Groups[1].Value.ToUpperInvariant() + named.Groups[2].Value
                            : number != null ? bitKind + number : string.Empty;
                        if (signal.Length == 0 || bit < 0 || bit > 7)
                        {
                            Warning(result, sheet.Name, r, sideCol, $"Device '{device}': signal '{id}' bit '{sheet.Cell(r, bitCol).Trim()}' not understood; not imported.");
                            continue;
                        }
                        tagName = $"{area}_{device}_{signal}";
                        address = $"%{area}{lastByte}.{bit}";
                        type = "Bool";
                        firstByte = lastByte.Value;
                        bytes = 1;
                    }

                    ModuleAddressSpec? range = ranges.FirstOrDefault(a => a.IoType == area
                        && firstByte >= a.StartAddress && firstByte + bytes <= a.StartAddress + (a.Length + 7) / 8);
                    if (range == null)
                    {
                        Error(result, sheet.Name, r, descCol, $"'{tagName}' {address} is outside the I/O of '{device}'.");
                        continue;
                    }
                    string where = $"{sheet.Name}!{RowRef(r)}";
                    if (usedTags.TryGetValue(tagName, out string? firstTag))
                    {
                        Error(result, sheet.Name, r, sideCol, $"Tag '{tagName}' already used at {firstTag}.");
                        continue;
                    }
                    if (usedAddresses.TryGetValue(address, out string? firstAddress))
                    {
                        Error(result, sheet.Name, r, byteCol, $"Address {address} of '{tagName}' already used at {firstAddress}.");
                        continue;
                    }
                    usedTags[tagName] = where;
                    usedAddresses[address] = where;
                    result.Document.IoTags.Add(new IoTagSpec
                    {
                        Device = plcName,
                        IoDevice = device,
                        ModuleName = range.ModuleName,
                        SubModuleName = range.SubModuleName,
                        TagTable = device,
                        Name = tagName,
                        Type = type,
                        Address = address,
                        Comment = desc,
                    });
                    count++;
                }
            }
            return count;
        }

        private static string Collapse(string text) => Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();

        private static string ControllerPrefix(string model)
        {
            Match m = Regex.Match(model, @"^[A-Z]+\d+", RegexOptions.IgnoreCase);
            return m.Success ? m.Value.ToUpperInvariant() : model;
        }


        // ------------------------------------------------------------------ catalog

        private sealed class CatalogIndex
        {
            private readonly IReadOnlyList<CatalogEntry> _types;
            public readonly Dictionary<string, CatalogEntry> Used = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
            public readonly List<CatalogEntry> Created = new List<CatalogEntry>();

            public CatalogIndex(IReadOnlyList<CatalogEntry> types) => _types = types;

            public string Resolve(string mlfb, CatalogItemRole role, Result result, string sheet, int row, string what)
            {
                string key = Compact(mlfb);
                List<CatalogEntry> matches = _types.Where(t => Compact(t.Mlfb) == key).ToList();
                if (matches.Count == 0)
                {
                    Error(result, sheet, row, 0, $"{what}: order number {mlfb} is not in the catalog.");
                    return string.Empty;
                }
                CatalogEntry chosen = matches.FirstOrDefault(t => t.Role == role) ?? matches[0];
                MarkUsed(chosen);
                return chosen.TypeKey;
            }

            /// <summary>
            /// Type of the head module for a device type. A station type without a TIA identifier
            /// (ET 200eco "station") is created through its head module, the entry with the same order
            /// number that has one — as the extraction of a TIA project writes it.
            /// </summary>
            public string HeadModuleKey(string deviceKey)
            {
                CatalogEntry? device = _types.FirstOrDefault(t => t.TypeKey.Equals(deviceKey, StringComparison.OrdinalIgnoreCase));
                if (device == null || !string.IsNullOrWhiteSpace(device.Identifier))
                    return deviceKey;
                CatalogEntry? head = _types.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Identifier) && Compact(t.Mlfb) == Compact(device.Mlfb));
                if (head == null)
                    return deviceKey;
                MarkUsed(head);
                return head.TypeKey;
            }

            public string Identifier(string typeKey) =>
                (Used.TryGetValue(typeKey, out CatalogEntry? e) ? e : _types.FirstOrDefault(t => t.TypeKey.Equals(typeKey, StringComparison.OrdinalIgnoreCase)))
                    ?.Identifier ?? string.Empty;

            public string Description(string typeKey) =>
                Used.TryGetValue(typeKey, out CatalogEntry? e) ? e.Description : string.Empty;

            public void MarkUsed(CatalogEntry entry) => Used[entry.TypeKey] = entry;

            public CatalogEntry? ByKey(string typeKey) =>
                _types.FirstOrDefault(t => t.TypeKey.Equals(typeKey, StringComparison.OrdinalIgnoreCase));

            /// <summary>The MOVI-C controller head type for a model such as "UHX65A".</summary>
            public CatalogEntry? FindGsdHead(string model)
            {
                string prefix = ControllerPrefix(model);
                return _types.FirstOrDefault(t => t.Role == CatalogItemRole.Root
                    && CatalogService.IsGsdIdentifier(t.Identifier)
                    && t.TypeKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            }

            /// <summary>A module type of the head's GSD file: from the catalog, or created.</summary>
            public CatalogEntry GsdModule(CatalogEntry head, string identifier, string typeKey, string description)
            {
                CatalogEntry? entry = _types.FirstOrDefault(t => t.Identifier.Equals(identifier, StringComparison.OrdinalIgnoreCase))
                    ?? Created.FirstOrDefault(t => t.Identifier.Equals(identifier, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                {
                    entry = new CatalogEntry
                    {
                        TypeKey = typeKey,
                        Mlfb = head.Mlfb,
                        TiaVersion = head.TiaVersion,
                        Description = description,
                        Role = CatalogItemRole.Module,
                        Identifier = identifier,
                    };
                    Created.Add(entry);
                }
                MarkUsed(entry);
                return entry;
            }
        }

        private static string Compact(string mlfb) => new string((mlfb ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        /// <summary>ET 200SP BusAdapter (6ES7193-6AR…, 6ES7193-6AS…): placed on the head, without a slot.</summary>
        private static bool IsBusAdapter(string mlfb)
        {
            string c = Compact(mlfb);
            return c.StartsWith("6ES71936AR", StringComparison.Ordinal) || c.StartsWith("6ES71936AS", StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ workbook helpers

        private static List<Sheet> LoadSheets(string path)
        {
            var sheets = new List<Sheet>();
            // Read a copy so a workbook open in Excel can still be imported.
            string temp = Path.Combine(Path.GetTempPath(), "tiao-eng-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            File.Copy(path, temp);
            try
            {
                using (var workbook = new XLWorkbook(temp))
                {
                    foreach (IXLWorksheet ws in workbook.Worksheets)
                    {
                        var sheet = new Sheet { Name = ws.Name };
                        IXLRange? used = ws.RangeUsed(XLCellsUsedOptions.Contents);
                        if (used == null)
                        {
                            sheets.Add(sheet);
                            continue;
                        }
                        int lastRow = used.LastRow().RowNumber();
                        int lastCol = used.LastColumn().ColumnNumber();
                        sheet.Rows = new string[lastRow][];
                        for (int r = 1; r <= lastRow; r++)
                        {
                            var row = new string[lastCol];
                            for (int c = 1; c <= lastCol; c++)
                                row[c - 1] = CellText(ws.Cell(r, c));
                            sheet.Rows[r - 1] = row;
                        }
                        sheets.Add(sheet);
                    }
                }
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
            return sheets;
        }

        /// <summary>The value Excel saved (formulas are not recalculated: the workbook has external links).</summary>
        private static string CellText(IXLCell cell)
        {
            XLCellValue value;
            try
            {
                value = cell.HasFormula ? cell.CachedValue : cell.Value;
            }
            catch
            {
                return string.Empty;
            }
            if (value.IsBlank || value.IsError)
                return string.Empty;
            if (value.IsNumber)
                return value.GetNumber().ToString(CultureInfo.InvariantCulture);
            if (value.IsText)
                return value.GetText();
            if (value.IsBoolean)
                return value.GetBoolean() ? "TRUE" : "FALSE";
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static bool RowContains(Sheet sheet, int row, string text)
        {
            for (int c = 0; c < sheet.Width(row); c++)
                if (sheet.Cell(row, c).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        private static int NextStationRow(Sheet sheet, int headerRow)
        {
            for (int r = headerRow + 1; r < sheet.Rows.Length; r++)
                if (RowContains(sheet, r, "CABECERA") && FindMlfb(sheet, r) != null)
                    return r;
            return sheet.Rows.Length;
        }

        private static int CardNumber(Sheet sheet, int row, out int column)
        {
            for (int c = 0; c < sheet.Width(row); c++)
            {
                Match m = CardRegex.Match(sheet.Cell(row, c));
                if (m.Success)
                {
                    column = c;
                    return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                }
            }
            column = -1;
            return 0;
        }

        private static string? FindMlfb(Sheet sheet, int row)
        {
            for (int c = 0; c < sheet.Width(row); c++)
            {
                Match m = MlfbRegex.Match(sheet.Cell(row, c));
                if (m.Success)
                    return NormalizeMlfb(m);
            }
            return null;
        }

        /// <summary>"6ES71326BH010BA0" / "6ES7 132-6BH01-0BA0" → "6ES7132-6BH01-0BA0".</summary>
        private static string NormalizeMlfb(Match m) =>
            (m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + "-" + m.Groups[4].Value + "-" + m.Groups[5].Value).ToUpperInvariant();

        private static string FirstText(Sheet sheet, int row, int fromCol, Func<string, bool> accept)
        {
            for (int c = fromCol; c < sheet.Width(row); c++)
            {
                string v = sheet.Cell(row, c).Trim();
                if (v.Length > 0 && accept(v))
                    return v;
            }
            return string.Empty;
        }

        private static int[]? Octets(Sheet sheet, int row, int fromCol)
        {
            var octets = new int[4];
            for (int i = 0; i < 4; i++)
            {
                int? v = Int(sheet.Cell(row, fromCol + i));
                if (v == null || v < 0 || v > 255)
                    return null;
                octets[i] = v.Value;
            }
            return octets;
        }

        private static int? Int(string text)
        {
            string t = (text ?? string.Empty).Trim();
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return v;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && Math.Abs(d - Math.Round(d)) < 1e-9)
                return (int)Math.Round(d);
            return null;
        }

        /// <summary>", 501, 502 y 506" → 3 more bytes; "y 2" → 1 more.</summary>
        private static int CountMoreBytes(string text) =>
            Regex.Matches(text ?? string.Empty, @"\d+").Count;

        private static bool SameSubnet(int[] a, int[] b, int[] mask)
        {
            for (int i = 0; i < 4; i++)
                if ((a[i] & mask[i]) != (b[i] & mask[i]))
                    return false;
            return true;
        }

        private static string Ip(int[]? octets) => octets == null ? string.Empty : string.Join(".", octets);

        private static string Area(string letter)
        {
            string l = letter.ToUpperInvariant();
            return l == "E" || l == "I" ? "I" : "Q";
        }

        private static string RowRef(int row) => (row + 1).ToString(CultureInfo.InvariantCulture);

        private static void Error(Result result, string source, int row, int col, string message) =>
            result.Issues.Add(new ParseIssue { Level = ParseIssueLevel.Error, Source = source, Row = row + 1, Column = col + 1, Message = message });

        private static void Warning(Result result, string source, int row, int col, string message) =>
            result.Issues.Add(new ParseIssue { Level = ParseIssueLevel.Warning, Source = source, Row = row + 1, Column = col + 1, Message = message });
    }
}
