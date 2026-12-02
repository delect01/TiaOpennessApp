using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>One I/O tag as edited in the editor's grid.</summary>
    public sealed class TagRow
    {
        public string Plc { get; set; } = string.Empty;
        public string TagTable { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = "Bool";
        public string Address { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;

        /// <summary>Filled from the address: the device / module whose I/Q range contains it.</summary>
        public string IoDevice { get; set; } = string.Empty;
        public string ModuleName { get; set; } = string.Empty;
        public string SubModuleName { get; set; } = string.Empty;

        public TagRow Clone() => (TagRow)MemberwiseClone();
    }

    public sealed class TagIssue
    {
        public int Row { get; set; }
        public string Message { get; set; } = string.Empty;

        /// <summary>Warnings do not block saving (existing tags outside module ranges).</summary>
        public bool IsWarning { get; set; }

        public override string ToString() => $"row {Row + 1}: {(IsWarning ? "(warning) " : string.Empty)}{Message}";
    }

    /// <summary>
    /// I/O tags of a project: free fields for users (name, type, address, table, comment), checked so
    /// that every address lies inside an approved I/Q range of the PLC's IO system. The owning device
    /// and module are derived from the address.
    /// </summary>
    public static class TagService
    {
        private static readonly Regex AddressPattern = new Regex(@"^%?([IQ])([BWDL]?)(\d+)(?:\.([0-7]))?$", RegexOptions.IgnoreCase);

        public static List<TagRow> Load(GenerationDocument doc) =>
            doc.IoTags.Select(t => new TagRow
            {
                Plc = t.Device,
                TagTable = t.TagTable,
                Name = t.Name,
                Type = t.Type,
                Address = t.Address,
                Comment = t.Comment,
                IoDevice = t.IoDevice,
                ModuleName = t.ModuleName,
                SubModuleName = t.SubModuleName,
            }).ToList();

        /// <summary>PLCs that can own tags: those that already do, plus CPU devices.</summary>
        public static List<string> PlcCandidates(GenerationDocument doc) =>
            doc.IoTags.Select(t => t.Device)
                .Concat(doc.Devices.Where(d => d.TypeKey.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0).Select(d => d.DeviceName))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// Checks every row and fills IoDevice / module from the address. Address rules (type/width and
        /// "inside an approved I/Q range") are errors for new or changed tags and only warnings for tags
        /// that already exist unchanged in the project (TIA allows tags without hardware behind them).
        /// </summary>
        public static List<TagIssue> Validate(GenerationDocument doc, IList<TagRow> rows)
        {
            var issues = new List<TagIssue>();
            var plcs = new HashSet<string>(PlcCandidates(doc), StringComparer.OrdinalIgnoreCase);
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var existing = new Dictionary<string, IoTagSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (IoTagSpec t in doc.IoTags)
                existing[ExistingKey(t.Device, t.Name, t.Type, t.Address)] = t;

            for (int i = 0; i < rows.Count; i++)
            {
                TagRow row = rows[i];
                void Issue(string message) => issues.Add(new TagIssue { Row = i, Message = $"{row.Name}: {message}" });
                IoTagSpec? unchanged = existing.TryGetValue(ExistingKey(row.Plc, row.Name?.Trim(), row.Type, NormalizeAddress(row.Address)), out IoTagSpec? e) ? e : null;
                void AddressIssue(string message) => issues.Add(new TagIssue { Row = i, Message = $"{row.Name}: {message}", IsWarning = unchanged != null });

                row.Name = (row.Name ?? string.Empty).Trim();
                row.Address = NormalizeAddress(row.Address);

                if (row.Name.Length == 0 || row.Name.Length > 128 || row.Name.IndexOf('"') >= 0)
                    Issue("name is empty, longer than 128 characters or contains '\"'.");
                if (string.IsNullOrWhiteSpace(row.TagTable))
                    Issue("tag table is empty.");
                if (!plcs.Contains(row.Plc ?? string.Empty))
                    Issue($"PLC '{row.Plc}' is not a PLC of the project.");

                string key = (row.Plc ?? string.Empty) + "\u0001" + row.Name;
                if (seen.TryGetValue(key, out int first))
                    Issue($"name repeated (also row {first + 1}); tag names are unique per PLC.");
                else
                    seen[key] = i;

                if (!TryParse(row.Address, out string ioType, out string width, out int byteNo, out int? bit))
                {
                    AddressIssue($"address '{row.Address}' is not an I/Q address (e.g. %I10.3, %IW20, %QD8).");
                    KeepExistingLink(row, unchanged);
                    continue;
                }

                int bits = CatalogDatabase.DataTypeBits(row.Type);
                string expectedWidth = bits switch { 1 => string.Empty, 8 => "B", 16 => "W", 32 => "D", 64 => "L", _ => width };
                if (bits == 1 && bit == null)
                    AddressIssue($"type {row.Type} needs a bit address (e.g. %{ioType}{byteNo}.0).");
                else if (bits > 1 && (bit != null || !string.Equals(width, expectedWidth, StringComparison.OrdinalIgnoreCase)))
                    AddressIssue($"type {row.Type} ({bits} bits) needs an address like %{ioType}{expectedWidth}{byteNo}.");

                int sizeBytes = Math.Max(1, bits / 8);
                ModuleAddressSpec? range = FindRange(doc, row.Plc ?? string.Empty, ioType, byteNo, sizeBytes);
                if (range == null)
                {
                    AddressIssue($"{row.Address} is not inside any approved I/Q range of PLC '{row.Plc}'" +
                                 (unchanged != null ? " (existing tag: allowed, but no hardware behind it)." : "."));
                    if (unchanged != null)
                        KeepExistingLink(row, unchanged);
                    else
                        row.IoDevice = row.ModuleName = row.SubModuleName = string.Empty;
                    continue;
                }
                row.IoDevice = range.Device;
                row.ModuleName = range.ModuleName;
                row.SubModuleName = range.SubModuleName;
            }
            return issues;
        }

        private static string NormalizeAddress(string? address)
        {
            string a = (address ?? string.Empty).Trim().ToUpperInvariant();
            return a.Length > 0 && !a.StartsWith("%", StringComparison.Ordinal) ? "%" + a : a;
        }

        private static string ExistingKey(string? plc, string? name, string? type, string? address) =>
            $"{plc}\u0001{name}\u0001{(type ?? string.Empty).Trim()}\u0001{NormalizeAddress(address)}";

        /// <summary>An unchanged existing tag keeps the device / module it had.</summary>
        private static void KeepExistingLink(TagRow row, IoTagSpec? existing)
        {
            if (existing == null)
                return;
            row.IoDevice = existing.IoDevice;
            row.ModuleName = existing.ModuleName;
            row.SubModuleName = existing.SubModuleName;
        }

        /// <summary>
        /// Validates and, if there are no errors (warnings allowed), replaces all the project's I/O tags in
        /// one transaction. Returns all issues; the save happened when none of them is an error.
        /// </summary>
        public static List<TagIssue> SaveAll(string projectDb, IList<TagRow> rows)
        {
            GenerationDocument doc = new DbGenerationReader(projectDb).Read().Document;
            List<TagIssue> issues = Validate(doc, rows);
            if (issues.Any(i => !i.IsWarning))
                return issues;

            using (SqliteConnection db = ProjectDatabase.Open(projectDb))
            using (SqliteTransaction tx = db.BeginTransaction())
            using (SqliteCommand command = db.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText = "DELETE FROM io_tags;";
                command.ExecuteNonQuery();

                command.CommandText = "INSERT INTO io_tags (device, io_device, module_name, sub_module_name, tag_table, name, type, address, comment) " +
                                      "VALUES (@a, @b, @c, @d, @e, @f, @g, @h, @i);";
                foreach (string p in new[] { "@a", "@b", "@c", "@d", "@e", "@f", "@g", "@h", "@i" })
                    command.Parameters.Add(new SqliteParameter(p, DBNull.Value));
                foreach (TagRow r in rows)
                {
                    object?[] values = { r.Plc, r.IoDevice, r.ModuleName, r.SubModuleName, r.TagTable.Trim(), r.Name, r.Type.Trim(), r.Address, r.Comment?.Trim() };
                    for (int i = 0; i < values.Length; i++)
                        command.Parameters[i].Value = string.IsNullOrEmpty(values[i] as string) ? DBNull.Value : values[i]!;
                    command.ExecuteNonQuery();
                }
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
            return issues;
        }

        /// <summary>
        /// Rows pasted from Excel (tab-separated): Name, Type, Address [, Comment [, Tag table]].
        /// A first line starting with "Name" is taken as a header.
        /// </summary>
        public static List<TagRow> ParsePaste(string text, string plc, string defaultTable)
        {
            var rows = new List<TagRow>();
            foreach (string raw in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Trim().Length == 0)
                    continue;
                string[] cells = raw.Split('\t').Select(c => c.Trim()).ToArray();
                if (rows.Count == 0 && cells[0].Equals("Name", StringComparison.OrdinalIgnoreCase))
                    continue;
                rows.Add(new TagRow
                {
                    Plc = plc,
                    Name = cells.ElementAtOrDefault(0) ?? string.Empty,
                    Type = string.IsNullOrWhiteSpace(cells.ElementAtOrDefault(1)) ? "Bool" : cells[1],
                    Address = cells.ElementAtOrDefault(2) ?? string.Empty,
                    Comment = cells.ElementAtOrDefault(3) ?? string.Empty,
                    TagTable = string.IsNullOrWhiteSpace(cells.ElementAtOrDefault(4)) ? defaultTable : cells[4],
                });
            }
            return rows;
        }

        /// <summary>Moves addresses by a number of bytes (bit and width are kept). Returns rows not shifted.</summary>
        public static List<string> Shift(IEnumerable<TagRow> rows, int bytes)
        {
            var notShifted = new List<string>();
            foreach (TagRow row in rows)
            {
                if (!TryParse(row.Address, out string io, out string width, out int byteNo, out int? bit) || byteNo + bytes < 0)
                {
                    notShifted.Add(row.Name);
                    continue;
                }
                row.Address = $"%{io}{width}{byteNo + bytes}" + (bit == null ? string.Empty : "." + bit.Value.ToString(CultureInfo.InvariantCulture));
            }
            return notShifted;
        }

        public static bool TryParse(string? address, out string ioType, out string width, out int byteNo, out int? bit)
        {
            ioType = width = string.Empty;
            byteNo = 0;
            bit = null;
            Match m = AddressPattern.Match((address ?? string.Empty).Trim());
            if (!m.Success)
                return false;
            ioType = m.Groups[1].Value.ToUpperInvariant();
            width = m.Groups[2].Value.ToUpperInvariant();
            byteNo = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (m.Groups[4].Success)
            {
                if (width.Length > 0)
                    return false; // %IW10.1 is not valid
                bit = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            }
            else if (width.Length == 0)
            {
                return false; // %I10 without bit
            }
            return true;
        }

        /// <summary>I/Q range of the PLC's address space (its own modules + devices on its IO systems) containing the bytes.</summary>
        private static ModuleAddressSpec? FindRange(GenerationDocument doc, string plc, string ioType, int byteNo, int sizeBytes)
        {
            var systems = doc.Interfaces
                .Where(i => Same(i.Device, plc) && i.MasterIoSystem.Length > 0)
                .Select(i => (i.Subnet, i.MasterIoSystem, i.MasterIoSystemNumber))
                .ToList();
            var devices = new HashSet<string>(doc.Interfaces
                .Where(i => systems.Any(s => Same(i.Subnet, s.Subnet) && Same(i.MasterIoSystem, s.MasterIoSystem)
                                             && (s.MasterIoSystemNumber == null || i.MasterIoSystemNumber == s.MasterIoSystemNumber)))
                .Select(i => i.Device), StringComparer.OrdinalIgnoreCase) { plc };

            return doc.ModuleAddresses.FirstOrDefault(a =>
                devices.Contains(a.Device) && Same(a.IoType, ioType) && a.Length > 0
                && byteNo >= a.StartAddress && byteNo + sizeBytes - 1 <= a.StartAddress + (a.Length + 7) / 8 - 1);
        }

        private static bool Same(string? a, string? b) => string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}
