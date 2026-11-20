using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>Free fields of one interface, as edited by a user.</summary>
    public sealed class InterfaceEdit
    {
        public string InterfaceItem { get; set; } = string.Empty;
        public string IpAddress { get; set; } = string.Empty;
        public string PnDeviceName { get; set; } = string.Empty;
    }

    public sealed class ProjectCheckReport
    {
        public string CatalogVersion { get; set; } = string.Empty;
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool CanGenerate => Errors.Count == 0;
    }

    /// <summary>
    /// Project operations for the user editor. Users only change free fields; hardware comes from
    /// kits (<see cref="KitInstanceService"/>) and is checked against the approved catalog.
    /// </summary>
    public static class ProjectEditService
    {
        /// <summary>Creates an empty project folder with project.db tied to the given catalog version.</summary>
        public static string CreateEmpty(string projectFolder, ApprovedCatalog catalog)
        {
            string folder = Path.GetFullPath(projectFolder);
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new IOException($"Project folder is not empty: {folder}");
            Directory.CreateDirectory(folder);

            return CreateEmptyDatabase(Path.Combine(folder, ProjectFolderService.DatabaseFileName), catalog);
        }

        /// <summary>
        /// Creates an empty project database at <paramref name="dbPath"/> (e.g. the TIAO
        /// &lt;P&gt;\Hardware\&lt;P&gt;.db) tied to the given catalog version. Refuses an existing file.
        /// </summary>
        public static string CreateEmptyDatabase(string dbPath, ApprovedCatalog catalog)
        {
            string db = Path.GetFullPath(dbPath);
            if (File.Exists(db))
                throw new IOException($"The project database already exists: {db}");
            Directory.CreateDirectory(Path.GetDirectoryName(db)!);
            using (SqliteConnection connection = ProjectDatabase.Open(db, create: true))
            {
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.CreatedUtc, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.Source, "new project");
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.CatalogVersion, catalog.Version);
            }
            SqliteConnection.ClearAllPools();
            return db;
        }

        /// <summary>
        /// For a project that did not start from kits (e.g. extracted from TIA): links each device to
        /// the approved kit it is a copy of, then checks the project against the catalog and, when it
        /// is approved, records the catalog version in the project.
        /// </summary>
        public static (KitAssignmentResult Kits, ApprovalReport Approval) LinkKitsAndApprove(string projectDb, ApprovedCatalog catalog)
        {
            KitAssignmentResult kits = KitMatcher.AssignKits(projectDb, catalog.Kits);
            var reader = new DbGenerationReader(projectDb);
            GenerationParseResult doc = reader.Read();
            ApprovalReport approval = ApprovalService.Check(doc.Document, reader.ProjectCatalog, catalog, null);
            if (approval.IsApproved)
            {
                using (SqliteConnection db = ProjectDatabase.Open(projectDb))
                    ProjectDatabase.SetInfo(db, null, ProjectDatabase.InfoKeys.CatalogVersion, catalog.Version);
                SqliteConnection.ClearAllPools();
            }
            return (kits, approval);
        }

        /// <summary>Changes the free fields of a device (comment, IP and PROFINET name per interface).</summary>
        public static List<string> UpdateFreeFields(string projectDb, string deviceName, string? comment, IReadOnlyList<InterfaceEdit> interfaces)
        {
            var errors = new List<string>();
            GenerationDocument doc = new DbGenerationReader(projectDb).Read().Document;
            if (!doc.Devices.Any(d => Same(d.DeviceName, deviceName)))
            {
                errors.Add($"Device '{deviceName}' not found.");
                return errors;
            }

            foreach (InterfaceEdit edit in interfaces)
            {
                InterfaceSpec? current = doc.Interfaces.FirstOrDefault(i => Same(i.Device, deviceName) && Same(i.InterfaceItem, edit.InterfaceItem));
                if (current == null)
                {
                    errors.Add($"Interface '{edit.InterfaceItem}' not found.");
                    continue;
                }
                if (edit.IpAddress.Length > 0 && !Regex.IsMatch(edit.IpAddress, @"^\d{1,3}(\.\d{1,3}){3}$"))
                    errors.Add($"{edit.InterfaceItem}: IP address '{edit.IpAddress}' is not valid.");
                if (current.Subnet.Length == 0)
                    continue;
                InterfaceSpec? ipOwner = edit.IpAddress.Length == 0 ? null : doc.Interfaces.FirstOrDefault(i =>
                    Same(i.Subnet, current.Subnet) && Same(i.IpAddress, edit.IpAddress) && !(Same(i.Device, deviceName) && Same(i.InterfaceItem, edit.InterfaceItem)));
                if (ipOwner != null)
                    errors.Add($"{edit.InterfaceItem}: IP {edit.IpAddress} is already used by '{ipOwner.Device}'.");
                InterfaceSpec? pnOwner = edit.PnDeviceName.Length == 0 ? null : doc.Interfaces.FirstOrDefault(i =>
                    Same(i.Subnet, current.Subnet) && Same(i.PnDeviceName, edit.PnDeviceName) && !(Same(i.Device, deviceName) && Same(i.InterfaceItem, edit.InterfaceItem)));
                if (pnOwner != null)
                    errors.Add($"{edit.InterfaceItem}: PROFINET name '{edit.PnDeviceName}' is already used by '{pnOwner.Device}'.");
            }
            if (errors.Count > 0)
                return errors;

            using (SqliteConnection db = ProjectDatabase.Open(projectDb))
            using (SqliteTransaction tx = db.BeginTransaction())
            {
                Exec(db, tx, "UPDATE devices SET comment = @a WHERE device_name = @b;", comment, deviceName);
                foreach (InterfaceEdit edit in interfaces)
                    Exec(db, tx, "UPDATE interfaces SET ip_address = @a, pn_device_name = @b WHERE device = @c AND interface_item = @d;",
                        Null(edit.IpAddress), Null(edit.PnDeviceName), deviceName, edit.InterfaceItem);
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
            return errors;
        }

        /// <summary>
        /// Renames a device: every reference follows (modules, interfaces, I/Q, tags, blocks, kit_id stays),
        /// module / submodule names containing the old name are renamed ("ETH05_1" → "ETH06_1"), the
        /// PROFINET name too when it was the default (old name in lower case) and, optionally, tag names
        /// containing the old name (tags created from kit templates).
        /// </summary>
        public static List<string> RenameDevice(string projectDb, string oldName, string newName, bool renameTags)
        {
            var errors = new List<string>();
            newName = (newName ?? string.Empty).Trim();
            GenerationDocument doc = new DbGenerationReader(projectDb).Read().Document;

            if (!doc.Devices.Any(d => Same(d.DeviceName, oldName)))
                errors.Add($"Device '{oldName}' not found.");
            if (!Regex.IsMatch(newName, @"^[A-Za-z0-9_\-\.]+$"))
                errors.Add($"'{newName}' must use letters, digits, '_', '-' or '.'.");
            else if (!Same(oldName, newName) && doc.Devices.Any(d => Same(d.DeviceName, newName)))
                errors.Add($"A device named '{newName}' already exists.");
            if (renameTags)
            {
                foreach (IoTagSpec tag in doc.IoTags.Where(t => Same(t.IoDevice, oldName) && t.Name.IndexOf(oldName, StringComparison.Ordinal) >= 0))
                {
                    string renamed = tag.Name.Replace(oldName, newName);
                    if (doc.IoTags.Any(t => Same(t.Device, tag.Device) && Same(t.Name, renamed) && !ReferenceEquals(t, tag)))
                        errors.Add($"Tag '{tag.Name}' would become '{renamed}', which already exists.");
                }
            }
            // TIA shows a station by its head module (CPU / IM): it takes the device name too.
            DeviceSpec? renamedDevice = doc.Devices.FirstOrDefault(d => Same(d.DeviceName, oldName));
            string? head = renamedDevice == null ? null
                : KitInstanceService.HeadModuleName(doc.Modules.Where(m => Same(m.Device, oldName)), renamedDevice.TypeKey);
            string? headAfterReplace = head?.Replace(oldName, newName);
            bool headDiffers = headAfterReplace != null && headAfterReplace != newName;
            if (errors.Count > 0 || (oldName == newName && !headDiffers))
                return errors;

            using (SqliteConnection db = ProjectDatabase.Open(projectDb))
            using (SqliteTransaction tx = db.BeginTransaction())
            {
                // Foreign keys ON UPDATE CASCADE carry the new name to every table that references the device.
                Exec(db, tx, "UPDATE devices SET device_name = @a WHERE device_name = @b;", newName, oldName);
                Exec(db, tx, "UPDATE modules SET module_name = REPLACE(module_name, @a, @b) WHERE device = @b;", oldName, newName);
                Exec(db, tx, "UPDATE module_addresses SET module_name = REPLACE(module_name, @a, @b), sub_module_name = REPLACE(sub_module_name, @a, @b) WHERE device = @b;", oldName, newName);
                Exec(db, tx, "UPDATE io_tags SET module_name = REPLACE(module_name, @a, @b), sub_module_name = REPLACE(sub_module_name, @a, @b) WHERE io_device = @b;", oldName, newName);
                Exec(db, tx, "UPDATE interfaces SET pn_device_name = @b WHERE device = @b AND pn_device_name = @a;", oldName.ToLowerInvariant(), newName.ToLowerInvariant());
                if (renameTags)
                    Exec(db, tx, "UPDATE io_tags SET name = REPLACE(name, @a, @b) WHERE io_device = @b;", oldName, newName);
                if (headDiffers)
                {
                    Exec(db, tx, "UPDATE modules SET module_name = @b WHERE device = @b AND module_name = @a;", headAfterReplace!, newName);
                    Exec(db, tx, "UPDATE module_addresses SET module_name = CASE WHEN module_name = @a THEN @b ELSE module_name END, sub_module_name = CASE WHEN sub_module_name = @a THEN @b ELSE sub_module_name END WHERE device = @b;", headAfterReplace!, newName);
                    Exec(db, tx, "UPDATE io_tags SET module_name = CASE WHEN module_name = @a THEN @b ELSE module_name END, sub_module_name = CASE WHEN sub_module_name = @a THEN @b ELSE sub_module_name END WHERE io_device = @b;", headAfterReplace!, newName);
                }
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
            return errors;
        }

        /// <summary>
        /// Removes a module of a modular device (its row and I/Q ranges). Tags inside its ranges block the
        /// removal unless <paramref name="deleteTags"/> is set. Fixed modules of the kit cannot be removed.
        /// </summary>
        public static List<string> RemoveModule(string projectDb, ApprovedCatalog catalog, string deviceName, string moduleName, bool deleteTags)
        {
            var errors = new List<string>();
            GenerationDocument doc = new DbGenerationReader(projectDb).Read().Document;
            DeviceSpec? device = doc.Devices.FirstOrDefault(d => Same(d.DeviceName, deviceName));
            var kit = device?.KitId == null ? null : catalog.FindKit(device.KitId);
            if (device == null || kit == null)
            {
                errors.Add($"Device '{deviceName}' is not linked to a kit of catalog v{catalog.Version}.");
                return errors;
            }
            if (kit.Modules.Any(m => Same(KitService.Expand(m.ModuleName, deviceName), moduleName)))
            {
                errors.Add($"'{moduleName}' is a fixed module of kit '{kit.Id}' and cannot be removed.");
                return errors;
            }
            bool exists = doc.Modules.Any(m => Same(m.Device, deviceName) && Same(m.ModuleName, moduleName))
                          || doc.ModuleAddresses.Any(a => Same(a.Device, deviceName) && Same(a.ModuleName, moduleName));
            if (!exists)
            {
                errors.Add($"Module '{moduleName}' not found on '{deviceName}'.");
                return errors;
            }
            int tags = doc.IoTags.Count(t => Same(t.IoDevice, deviceName) && Same(t.ModuleName, moduleName));
            if (tags > 0 && !deleteTags)
            {
                errors.Add($"{tags} tag(s) use module '{moduleName}'. Delete or move them first, or remove the module with its tags.");
                return errors;
            }

            using (SqliteConnection db = ProjectDatabase.Open(projectDb))
            using (SqliteTransaction tx = db.BeginTransaction())
            {
                Exec(db, tx, "DELETE FROM io_tags WHERE io_device = @a AND module_name = @b;", deviceName, moduleName);
                Exec(db, tx, "DELETE FROM module_addresses WHERE device = @a AND module_name = @b;", deviceName, moduleName);
                Exec(db, tx, "DELETE FROM modules WHERE device = @a AND module_name = @b;", deviceName, moduleName);
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
            return errors;
        }

        /// <summary>Deletes a device and everything that belongs to it (modules, interfaces, I/Q, tags, blocks).</summary>
        public static void DeleteDevice(string projectDb, string deviceName)
        {
            using (SqliteConnection db = ProjectDatabase.Open(projectDb))
            using (SqliteTransaction tx = db.BeginTransaction())
            {
                Exec(db, tx, "DELETE FROM io_tags WHERE io_device = @a OR device = @a;", deviceName);
                Exec(db, tx, "DELETE FROM blocks WHERE device = @a;", deviceName);
                Exec(db, tx, "DELETE FROM module_addresses WHERE device = @a;", deviceName);
                Exec(db, tx, "DELETE FROM interfaces WHERE device = @a;", deviceName);
                Exec(db, tx, "DELETE FROM modules WHERE device = @a;", deviceName);
                Exec(db, tx, "DELETE FROM devices WHERE device_name = @a;", deviceName);
                tx.Commit();
            }
            SqliteConnection.ClearAllPools();
        }

        /// <summary>
        /// Same checks as before generation: approval against the approved catalog (kits, locked
        /// fields, version) and the normal validation with the APPROVED types.
        /// </summary>
        public static ProjectCheckReport Check(string projectDb, ApprovedCatalog catalog)
        {
            var report = new ProjectCheckReport { CatalogVersion = catalog.Version };
            var reader = new DbGenerationReader(projectDb);
            GenerationParseResult parse = reader.Read();
            foreach (ParseIssue issue in parse.Issues)
                (issue.Level == ParseIssueLevel.Error ? report.Errors : report.Warnings).Add($"{issue.Source}: {issue.Message}");
            if (parse.HasErrors)
                return report;

            reader.Info.TryGetValue(ProjectDatabase.InfoKeys.CatalogVersion, out string? projectVersion);
            ApprovalReport approval = ApprovalService.Check(parse.Document, reader.ProjectCatalog, catalog, projectVersion);
            report.Errors.AddRange(approval.Errors);
            report.Warnings.AddRange(approval.Warnings);

            ValidationReport validation = new ValidationService(ApprovalService.GenerationCatalog(catalog),
                Path.GetDirectoryName(Path.GetFullPath(projectDb))).Validate(parse.Document);
            foreach (ValidationIssue issue in validation.Issues)
            {
                string item = issue.Item.Length > 0 ? $"{issue.Section} · {issue.Item}" : issue.Section;
                (issue.Level == ParseIssueLevel.Error ? report.Errors : report.Warnings).Add($"{item}: {issue.Message}");
            }

            // I/O tags: names, PLC, address format and module ranges (existing tags outside ranges = warnings).
            foreach (TagIssue issue in TagService.Validate(parse.Document, TagService.Load(parse.Document)))
                (issue.IsWarning ? report.Warnings : report.Errors).Add($"I/O tag {issue.Message}");
            return report;
        }

        private static object? Null(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();

        private static void Exec(SqliteConnection db, SqliteTransaction tx, string sql, params object?[] values)
        {
            using (SqliteCommand command = db.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText = sql;
                for (int i = 0; i < values.Length; i++)
                    command.Parameters.AddWithValue("@" + (char)('a' + i), values[i] ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        private static bool Same(string? a, string? b) =>
            string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
