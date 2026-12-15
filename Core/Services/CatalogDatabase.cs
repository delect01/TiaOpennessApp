using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Approved catalog database (<c>catalog.db</c>). The administrator edits a "catalog source"
    /// copy; publishing signs a copy of it into a package. Version in <c>PRAGMA user_version</c>:
    /// v1 = catalog_info + types; v2 = + kits (one row per kit, definition stored as JSON);
    /// v3 = + block_packages (one row per block package, definition as JSON; XML files in the package folder);
    /// v4 = + tag_templates (I/O tags every module of a type gets) and plc_types (the PLC data types they use).
    /// </summary>
    public static class CatalogDatabase
    {
        public const int CurrentSchemaVersion = 4;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };

        public static SqliteConnection Open(string path, bool create = false)
        {
            string full = Path.GetFullPath(path);
            if (!create && !File.Exists(full))
                throw new FileNotFoundException($"Catalog database not found: {full}", full);
            string? directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory!);

            var connection = new SqliteConnection($"Data Source={full};Pooling=False");
            try
            {
                connection.Open();
                Execute(connection, null, "PRAGMA foreign_keys = ON;");
                EnsureSchema(connection);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        public static SqliteConnection OpenReadOnly(string path)
        {
            var connection = new SqliteConnection($"Data Source={Path.GetFullPath(path)};Mode=ReadOnly;Pooling=False");
            connection.Open();
            return connection;
        }

        public static int GetSchemaVersion(SqliteConnection connection) =>
            Convert.ToInt32(Scalar(connection, "PRAGMA user_version;") ?? 0, CultureInfo.InvariantCulture);

        private static void EnsureSchema(SqliteConnection connection)
        {
            int version = GetSchemaVersion(connection);

            // Never "upgrade" another kind of database (ProgramBlocks.db, a project .db...) into a catalog:
            // their user_version numbers overlap with the catalog's. Checked before the version, so a
            // project .db at a higher schema version is reported as "not a catalog", not "newer".
            bool hasTypes = Convert.ToInt64(Scalar(connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'types';") ?? 0L, CultureInfo.InvariantCulture) > 0;
            bool hasTables = Convert.ToInt64(Scalar(connection,
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';") ?? 0L, CultureInfo.InvariantCulture) > 0;
            if (hasTables && !hasTypes)
                throw new InvalidDataException(
                    $"'{connection.DataSource}' is not a catalog database (no 'types' table). " +
                    "Choose the catalog source, e.g. TIAO\\Catalog\\Catalog.db.");
            if (version > CurrentSchemaVersion)
                throw new InvalidOperationException(
                    $"Catalog database schema v{version} is newer than this application (v{CurrentSchemaVersion}).");

            if (version < 1)
                Step(connection, 1, SchemaV1);
            if (version < 2)
                Step(connection, 2, MigrateV1ToV2);
            if (version < 3)
                Step(connection, 3, MigrateV2ToV3);
            if (version < 4)
                Step(connection, 4, MigrateV3ToV4);
        }

        // ------------------------------------------------------------------ info

        public static string? GetInfo(SqliteConnection connection, string key) =>
            Scalar(connection, "SELECT value FROM catalog_info WHERE key = @k;", ("@k", key)) as string;

        public static void SetInfo(SqliteConnection connection, string key, string? value) =>
            Execute(connection, null,
                "INSERT INTO catalog_info (key, value) VALUES (@k, @v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;",
                ("@k", key), ("@v", value));

        // ------------------------------------------------------------------ types

        /// <summary>Inserts or updates types (by type key). Returns (added, updated).</summary>
        public static (int Added, int Updated) UpsertTypes(SqliteConnection connection, IEnumerable<CatalogEntry> types)
        {
            int added = 0, updated = 0;
            using (SqliteTransaction transaction = connection.BeginTransaction())
            {
                foreach (CatalogEntry t in types)
                {
                    bool exists = Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM types WHERE type_key = @k;",
                        ("@k", t.TypeKey)) ?? 0L, CultureInfo.InvariantCulture) > 0;
                    Execute(connection, transaction,
                        "INSERT INTO types (type_key, mlfb, tia_version, description, role, identifier) " +
                        "VALUES (@k, @m, @v, @d, @r, @i) ON CONFLICT(type_key) DO UPDATE SET " +
                        "mlfb = excluded.mlfb, tia_version = excluded.tia_version, description = excluded.description, " +
                        "role = excluded.role, identifier = excluded.identifier;",
                        ("@k", t.TypeKey), ("@m", t.Mlfb), ("@v", t.TiaVersion), ("@d", t.Description),
                        ("@r", t.Role.ToString()), ("@i", t.Identifier));
                    if (exists) updated++; else added++;
                }
                transaction.Commit();
            }
            return (added, updated);
        }

        /// <summary>Adds or updates one type after checking its fields.</summary>
        public static void SaveType(SqliteConnection connection, CatalogEntry type)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(type.TypeKey) || type.TypeKey.Any(char.IsWhiteSpace))
                errors.Add("Type key is required and cannot contain spaces.");
            if (string.IsNullOrWhiteSpace(type.Identifier))
                errors.Add("Type identifier is required (e.g. 'OrderNumber:6ES7 515-2FN03-0AB0/V3.0' or 'GSD:...').");
            if (errors.Count > 0)
                throw new InvalidDataException($"Type '{type.TypeKey}' is not valid: {string.Join(" ", errors)}");
            UpsertTypes(connection, new[] { type });
        }

        /// <summary>Kits that use a type (as device type, fixed module or allowed module).</summary>
        public static List<string> KitsUsingType(SqliteConnection connection, string typeKey) =>
            LoadKits(connection)
                .Where(k => string.Equals(k.DeviceTypeKey, typeKey, StringComparison.OrdinalIgnoreCase)
                            || k.Modules.Any(m => string.Equals(m.TypeKey, typeKey, StringComparison.OrdinalIgnoreCase))
                            || k.AllowedModules.Any(o => string.Equals(o.TypeKey, typeKey, StringComparison.OrdinalIgnoreCase)))
                .Select(k => k.Id)
                .ToList();

        /// <summary>Deletes a type; refused while any kit uses it.</summary>
        public static void DeleteType(SqliteConnection connection, string typeKey)
        {
            List<string> users = KitsUsingType(connection, typeKey);
            if (users.Count > 0)
                throw new InvalidDataException($"Type '{typeKey}' is used by kit(s) {string.Join(", ", users)}; change or delete those kits first.");
            ExecuteCount(connection, "DELETE FROM types WHERE type_key = @k;", ("@k", typeKey));
        }

        public static List<CatalogEntry> LoadTypes(SqliteConnection connection)
        {
            var types = new List<CatalogEntry>();
            Query(connection, "SELECT type_key, mlfb, tia_version, description, role, identifier FROM types ORDER BY type_key;", r =>
                types.Add(new CatalogEntry
                {
                    TypeKey = r.GetString(0),
                    Mlfb = Text(r, 1),
                    TiaVersion = Text(r, 2),
                    Description = Text(r, 3),
                    Role = string.Equals(Text(r, 4), "Root", StringComparison.OrdinalIgnoreCase) ? CatalogItemRole.Root : CatalogItemRole.Module,
                    Identifier = Text(r, 5),
                }));
            return types;
        }

        // ------------------------------------------------------------------ kits

        /// <summary>Validates and stores a kit (replaces an existing kit with the same id).</summary>
        public static void SaveKit(SqliteConnection connection, KitDefinition kit)
        {
            List<string> errors = ValidateKit(kit, LoadTypes(connection),
                LoadBlockPackages(connection).Select(p => p.Id).ToList());
            if (errors.Count > 0)
                throw new InvalidDataException($"Kit '{kit.Id}' is not valid:{Environment.NewLine}  " +
                                               string.Join(Environment.NewLine + "  ", errors));

            Execute(connection, null,
                "INSERT INTO kits (kit_id, name, device_type_key, definition_json, modified_utc) " +
                "VALUES (@id, @n, @t, @j, @m) ON CONFLICT(kit_id) DO UPDATE SET name = excluded.name, " +
                "device_type_key = excluded.device_type_key, definition_json = excluded.definition_json, modified_utc = excluded.modified_utc;",
                ("@id", kit.Id), ("@n", kit.Name), ("@t", kit.DeviceTypeKey),
                ("@j", JsonSerializer.Serialize(kit, JsonOptions)),
                ("@m", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)));
        }

        public static bool DeleteKit(SqliteConnection connection, string kitId) =>
            Convert.ToInt32(ExecuteCount(connection, "DELETE FROM kits WHERE kit_id = @id;", ("@id", kitId))) > 0;

        public static List<KitDefinition> LoadKits(SqliteConnection connection)
        {
            var kits = new List<KitDefinition>();
            if (GetSchemaVersion(connection) < 2)
                return kits;
            Query(connection, "SELECT definition_json FROM kits ORDER BY kit_id;", r =>
            {
                KitDefinition? kit = JsonSerializer.Deserialize<KitDefinition>(r.GetString(0), JsonOptions);
                if (kit != null)
                    kits.Add(kit);
            });
            return kits;
        }

        /// <summary>Rules every kit must meet (types approved, roles, I/Q, lengths, tags inside ranges).</summary>
        public static List<string> ValidateKit(KitDefinition kit, IReadOnlyList<CatalogEntry> types, IReadOnlyList<string>? packageIds = null)
        {
            var errors = new List<string>();
            CatalogEntry? Type(string key) => types.FirstOrDefault(t => string.Equals(t.TypeKey, key, StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(kit.Id) || !kit.Id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.'))
                errors.Add("Id must be letters, digits, '_', '-' or '.'.");
            if (string.IsNullOrWhiteSpace(kit.Name))
                errors.Add("Name is required.");

            CatalogEntry? deviceType = Type(kit.DeviceTypeKey);
            if (deviceType == null)
                errors.Add($"Device type '{kit.DeviceTypeKey}' is not in the catalog types.");
            else if (deviceType.Role != CatalogItemRole.Root)
                errors.Add($"Device type '{kit.DeviceTypeKey}' is a module type, not a station type.");

            foreach (KitModule m in kit.Modules)
            {
                if (string.IsNullOrWhiteSpace(m.ModuleName))
                    errors.Add("A module has no name.");
                if (Type(m.TypeKey) == null)
                    errors.Add($"Module '{m.ModuleName}': type '{m.TypeKey}' is not in the catalog types.");
            }
            foreach (var dup in kit.Modules.GroupBy(m => m.ModuleName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Module name '{dup.Key}' is repeated.");

            foreach (KitInterface i in kit.Interfaces)
            {
                if (string.IsNullOrWhiteSpace(i.InterfaceItem))
                    errors.Add("An interface has no name.");
            }

            foreach (KitAddress a in kit.Addresses)
            {
                if (a.IoType != "I" && a.IoType != "Q")
                    errors.Add($"Address '{a.ModuleName}/{a.SubModuleName}': IoType must be I or Q.");
                if (a.LengthBits <= 0)
                    errors.Add($"Address '{a.ModuleName}/{a.SubModuleName}': length must be > 0 bits.");
            }

            foreach (KitModuleOption o in kit.AllowedModules)
            {
                if (string.IsNullOrWhiteSpace(o.Name))
                    errors.Add("An allowed module has no name.");
                if (!string.IsNullOrWhiteSpace(o.TypeKey) && Type(o.TypeKey) == null)
                    errors.Add($"Allowed module '{o.Name}': type '{o.TypeKey}' is not in the catalog types.");
                if (string.IsNullOrWhiteSpace(o.TypeKey) && o.Addresses.Count == 0)
                    errors.Add($"Allowed module '{o.Name}': needs a catalog type or at least one I/Q range.");
                if (o.MinSlot != null && o.MaxSlot != null && o.MinSlot > o.MaxSlot)
                    errors.Add($"Allowed module '{o.Name}': slot range {o.MinSlot}..{o.MaxSlot} is empty.");
                foreach (KitAddress a in o.Addresses.Where(a => (a.IoType != "I" && a.IoType != "Q") || a.LengthBits <= 0))
                    errors.Add($"Allowed module '{o.Name}': range '{a.SubModuleName}' needs I/Q and a length > 0.");
            }

            foreach (KitTag t in kit.Tags)
            {
                KitAddress? range = kit.Addresses.FirstOrDefault(a =>
                    string.Equals(a.ModuleName, t.ModuleName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.SubModuleName, t.SubModuleName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.IoType, t.IoType, StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrWhiteSpace(t.Name) || string.IsNullOrWhiteSpace(t.DataType))
                    errors.Add("A tag template has no name or data type.");
                else if (range == null)
                    errors.Add($"Tag '{t.Name}': no {t.IoType} range for '{t.ModuleName}/{t.SubModuleName}' in the kit.");
                else if (t.BitOffset < 0 || t.BitOffset + DataTypeBits(t.DataType) > range.LengthBits)
                    errors.Add($"Tag '{t.Name}': offset {t.BitOffset} + {DataTypeBits(t.DataType)} bits is outside the {range.LengthBits}-bit range.");
            }

            // Block packages the kit brings must exist in the same catalog (when the packages are known).
            if (packageIds != null)
            {
                foreach (string id in kit.BlockPackageIds.Where(id => !packageIds.Contains(id, StringComparer.OrdinalIgnoreCase)))
                    errors.Add($"Block package '{id}' is not in the catalog.");
            }

            return errors;
        }

        /// <summary>Size in bits of the elementary types used for I/O tags (unknown types count as 1 bit).</summary>
        public static int DataTypeBits(string dataType)
        {
            switch ((dataType ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "BYTE": case "SINT": case "USINT": case "CHAR": return 8;
                case "WORD": case "INT": case "UINT": return 16;
                case "DWORD": case "DINT": case "UDINT": case "REAL": case "TIME": return 32;
                case "LWORD": case "LINT": case "ULINT": case "LREAL": return 64;
                default: return 1;
            }
        }

        // ------------------------------------------------------------------ block packages

        /// <summary>Stores a block package definition (replaces one with the same id). Files are handled by BlockPackageService.</summary>
        public static void SaveBlockPackage(SqliteConnection connection, BlockPackageDefinition package) =>
            Execute(connection, null,
                "INSERT INTO block_packages (package_id, name, version, definition_json, modified_utc) " +
                "VALUES (@id, @n, @v, @j, @m) ON CONFLICT(package_id) DO UPDATE SET name = excluded.name, " +
                "version = excluded.version, definition_json = excluded.definition_json, modified_utc = excluded.modified_utc;",
                ("@id", package.Id), ("@n", package.Name), ("@v", package.Version),
                ("@j", JsonSerializer.Serialize(package, JsonOptions)),
                ("@m", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)));

        public static bool DeleteBlockPackage(SqliteConnection connection, string packageId) =>
            ExecuteCount(connection, "DELETE FROM block_packages WHERE package_id = @id;", ("@id", packageId)) > 0;

        public static List<BlockPackageDefinition> LoadBlockPackages(SqliteConnection connection)
        {
            var packages = new List<BlockPackageDefinition>();
            if (GetSchemaVersion(connection) < 3)
                return packages;
            Query(connection, "SELECT definition_json FROM block_packages ORDER BY package_id;", r =>
            {
                BlockPackageDefinition? package = JsonSerializer.Deserialize<BlockPackageDefinition>(r.GetString(0), JsonOptions);
                if (package != null)
                    packages.Add(package);
            });
            return packages;
        }

        // ------------------------------------------------------------------ tag templates / PLC types

        public static List<TagTemplate> LoadTagTemplates(SqliteConnection connection)
        {
            var templates = new List<TagTemplate>();
            if (GetSchemaVersion(connection) < 4)
                return templates;
            Query(connection, "SELECT type_key, name, io_type, byte_offset, bit_offset, data_type, tag_table, comment " +
                              "FROM tag_templates ORDER BY type_key, id;", r =>
                templates.Add(new TagTemplate
                {
                    TypeKey = r.GetString(0),
                    Name = Text(r, 1),
                    IoType = Text(r, 2),
                    ByteOffset = r.IsDBNull(3) ? 0 : r.GetInt32(3),
                    BitOffset = r.IsDBNull(4) ? 0 : r.GetInt32(4),
                    DataType = Text(r, 5),
                    TagTable = Text(r, 6),
                    Comment = Text(r, 7),
                }));
            return templates;
        }

        public static List<PlcTypeDefinition> LoadPlcTypes(SqliteConnection connection)
        {
            var types = new List<PlcTypeDefinition>();
            if (GetSchemaVersion(connection) < 4)
                return types;
            Query(connection, "SELECT name, group_path, xml FROM plc_types ORDER BY name;", r =>
                types.Add(new PlcTypeDefinition { Name = r.GetString(0), GroupPath = Text(r, 1), Xml = Text(r, 2) }));
            return types;
        }

        /// <summary>
        /// Checks templates against the catalog types and the PLC types (those given plus those already
        /// in the catalog). Returns the errors (empty = valid).
        /// </summary>
        public static List<string> ValidateTagTemplates(IReadOnlyList<TagTemplate> templates, IReadOnlyList<CatalogEntry> types,
            IReadOnlyList<PlcTypeDefinition> plcTypes)
        {
            var errors = new List<string>();
            foreach (TagTemplate t in templates)
            {
                string where = $"{t.TypeKey} / {t.Name}";
                if (!types.Any(c => string.Equals(c.TypeKey, t.TypeKey, StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"{where}: type '{t.TypeKey}' is not in the catalog types.");
                if (string.IsNullOrWhiteSpace(t.Name) || t.Name.IndexOf('"') >= 0)
                    errors.Add($"{where}: the tag name is empty or contains '\"'.");
                if (t.IoType != "I" && t.IoType != "Q")
                    errors.Add($"{where}: IoType must be I or Q.");
                if (t.ByteOffset < 0 || t.BitOffset < 0 || t.BitOffset > 7)
                    errors.Add($"{where}: offset {t.ByteOffset}.{t.BitOffset} is not valid.");
                if (string.IsNullOrWhiteSpace(t.DataType))
                    errors.Add($"{where}: no data type.");
                else if (t.PlcTypeName != null)
                {
                    if (t.BitOffset != 0)
                        errors.Add($"{where}: a PLC data type starts at bit 0.");
                    PlcTypeFiles.Closure(new[] { t.PlcTypeName }, plcTypes, out List<string> missing);
                    foreach (string m in missing)
                        errors.Add($"{where}: PLC data type \"{m}\" is not in the catalog (give its XML).");
                }
                else if (DataTypeBits(t.DataType) > 1 && t.BitOffset != 0)
                    errors.Add($"{where}: a {t.DataType} starts at bit 0.");
            }
            foreach (var dup in templates.GroupBy(t => t.TypeKey + "\u0001" + t.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"{dup.First().TypeKey}: tag '{dup.First().Name}' is repeated.");
            return errors;
        }

        /// <summary>
        /// Replaces the tag templates of every type key present in <paramref name="templates"/> and adds or
        /// replaces the given PLC types (by name). Validated first; nothing is written when there are errors.
        /// </summary>
        public static void SaveTagTemplates(SqliteConnection connection, IReadOnlyList<TagTemplate> templates, IReadOnlyList<PlcTypeDefinition> plcTypes)
        {
            List<PlcTypeDefinition> allPlcTypes = LoadPlcTypes(connection)
                .Where(e => !plcTypes.Any(n => string.Equals(n.Name, e.Name, StringComparison.OrdinalIgnoreCase)))
                .Concat(plcTypes).ToList();
            List<string> errors = ValidateTagTemplates(templates, LoadTypes(connection), allPlcTypes);
            if (errors.Count > 0)
                throw new InvalidDataException("Tag templates are not valid:" + Environment.NewLine + "  " +
                                               string.Join(Environment.NewLine + "  ", errors));

            using (SqliteTransaction transaction = connection.BeginTransaction())
            {
                foreach (PlcTypeDefinition p in plcTypes)
                    Execute(connection, transaction,
                        "INSERT INTO plc_types (name, group_path, xml) VALUES (@n, @g, @x) " +
                        "ON CONFLICT(name) DO UPDATE SET group_path = excluded.group_path, xml = excluded.xml;",
                        ("@n", p.Name), ("@g", p.GroupPath), ("@x", p.Xml));
                foreach (string typeKey in templates.Select(t => t.TypeKey).Distinct(StringComparer.OrdinalIgnoreCase))
                    Execute(connection, transaction, "DELETE FROM tag_templates WHERE type_key = @k;", ("@k", typeKey));
                foreach (TagTemplate t in templates)
                    Execute(connection, transaction,
                        "INSERT INTO tag_templates (type_key, name, io_type, byte_offset, bit_offset, data_type, tag_table, comment) " +
                        "VALUES (@k, @n, @io, @by, @bi, @d, @tt, @c);",
                        ("@k", t.TypeKey), ("@n", t.Name), ("@io", t.IoType), ("@by", t.ByteOffset), ("@bi", t.BitOffset),
                        ("@d", t.DataType), ("@tt", t.TagTable), ("@c", t.Comment));
                transaction.Commit();
            }
        }

        /// <summary>Deletes the tag templates of one module type (the PLC types stay).</summary>
        public static int DeleteTagTemplates(SqliteConnection connection, string typeKey) =>
            ExecuteCount(connection, "DELETE FROM tag_templates WHERE type_key = @k;", ("@k", typeKey));

        /// <summary>
        /// PLC data types no template needs: not used by any template, directly or through another type.
        /// </summary>
        public static List<string> UnusedPlcTypes(SqliteConnection connection)
        {
            List<PlcTypeDefinition> all = LoadPlcTypes(connection);
            IEnumerable<string> used = LoadTagTemplates(connection).Select(t => t.PlcTypeName).Where(n => n != null).Select(n => n!);
            var needed = new HashSet<string>(PlcTypeFiles.Closure(used, all, out _).Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            return all.Where(t => !needed.Contains(t.Name)).Select(t => t.Name).ToList();
        }

        /// <summary>Deletes PLC data types by name; returns how many were deleted.</summary>
        public static int DeletePlcTypes(SqliteConnection connection, IEnumerable<string> names)
        {
            int count = 0;
            foreach (string name in names)
                count += ExecuteCount(connection, "DELETE FROM plc_types WHERE name = @n;", ("@n", name));
            return count;
        }

        // ------------------------------------------------------------------ schema

        private const string SchemaV1 = @"
CREATE TABLE catalog_info (key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE types (
    type_key    TEXT PRIMARY KEY COLLATE NOCASE,
    mlfb        TEXT,
    tia_version TEXT,
    description TEXT,
    role        TEXT NOT NULL CHECK (role IN ('Root', 'Module')),
    identifier  TEXT
);";

        private const string MigrateV1ToV2 = @"
CREATE TABLE kits (
    kit_id          TEXT PRIMARY KEY COLLATE NOCASE,
    name            TEXT NOT NULL,
    device_type_key TEXT NOT NULL REFERENCES types(type_key) ON UPDATE CASCADE ON DELETE RESTRICT,
    definition_json TEXT NOT NULL,
    modified_utc    TEXT
);
CREATE INDEX idx_kits_device_type ON kits(device_type_key);";

        private const string MigrateV2ToV3 = @"
CREATE TABLE block_packages (
    package_id      TEXT PRIMARY KEY COLLATE NOCASE,
    name            TEXT NOT NULL,
    version         TEXT NOT NULL,
    definition_json TEXT NOT NULL,
    modified_utc    TEXT
);";

        private const string MigrateV3ToV4 = @"
CREATE TABLE tag_templates (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    type_key    TEXT NOT NULL COLLATE NOCASE REFERENCES types(type_key) ON UPDATE CASCADE ON DELETE CASCADE,
    name        TEXT NOT NULL,
    io_type     TEXT NOT NULL CHECK (io_type IN ('I', 'Q')),
    byte_offset INTEGER NOT NULL DEFAULT 0,
    bit_offset  INTEGER NOT NULL DEFAULT 0,
    data_type   TEXT NOT NULL,
    tag_table   TEXT,
    comment     TEXT,
    UNIQUE(type_key, name)
);
CREATE TABLE plc_types (
    name       TEXT PRIMARY KEY COLLATE NOCASE,
    group_path TEXT,
    xml        TEXT NOT NULL
);";

        // ------------------------------------------------------------------ helpers

        private static void Step(SqliteConnection connection, int targetVersion, string sql)
        {
            using (SqliteTransaction transaction = connection.BeginTransaction())
            {
                Execute(connection, transaction, sql);
                Execute(connection, transaction, $"PRAGMA user_version = {targetVersion};");
                transaction.Commit();
            }
        }

        private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql,
            params (string Name, object? Value)[] parameters) =>
            ExecuteCount(connection, sql, transaction, parameters);

        private static int ExecuteCount(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters) =>
            ExecuteCount(connection, sql, null, parameters);

        private static int ExecuteCount(SqliteConnection connection, string sql, SqliteTransaction? transaction,
            params (string Name, object? Value)[] parameters)
        {
            using (SqliteCommand command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = sql;
                foreach (var (name, value) in parameters)
                    command.Parameters.AddWithValue(name, value ?? DBNull.Value);
                return command.ExecuteNonQuery();
            }
        }

        private static object? Scalar(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
        {
            using (SqliteCommand command = connection.CreateCommand())
            {
                command.CommandText = sql;
                foreach (var (name, value) in parameters)
                    command.Parameters.AddWithValue(name, value ?? DBNull.Value);
                object? result = command.ExecuteScalar();
                return result == DBNull.Value ? null : result;
            }
        }

        private static void Query(SqliteConnection connection, string sql, Action<SqliteDataReader> row)
        {
            using (SqliteCommand command = connection.CreateCommand())
            {
                command.CommandText = sql;
                using (SqliteDataReader reader = command.ExecuteReader())
                    while (reader.Read())
                        row(reader);
            }
        }

        private static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? string.Empty : r.GetString(i);
    }
}
