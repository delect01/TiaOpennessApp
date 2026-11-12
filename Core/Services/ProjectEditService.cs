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

            string db = Path.Combine(folder, ProjectFolderService.DatabaseFileName);
            using (SqliteConnection connection = ProjectDatabase.Open(db, create: true))
            {
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.CreatedUtc, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.Source, "new project");
                ProjectDatabase.SetInfo(connection, null, ProjectDatabase.InfoKeys.CatalogVersion, catalog.Version);
            }
            SqliteConnection.ClearAllPools();
            return db;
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
