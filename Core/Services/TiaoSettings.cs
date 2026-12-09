using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Settings shared by the TIAO GUI and the net48 engine/CLI, stored in
    /// %AppData%\TIAO\settings.json (outside the data root, because it says where the data root is).
    /// Missing or unreadable file = defaults.
    /// </summary>
    public sealed class TiaoSettings
    {
        /// <summary>Data root (Hardware, Catalog, Program, Exports). Empty = Documents\TIAO.</summary>
        public string? DataRoot { get; set; }

        /// <summary>Approved catalog root on the network share (folder holding current.txt).</summary>
        public string? ApprovedCatalogRoot { get; set; }

        /// <summary>
        /// Private catalog key (administrators only). A valid one turns on the Admin mode of
        /// TIAO Engineering (see <see cref="TiaoAdmin"/>) and is used to publish the catalog.
        /// </summary>
        public string? PrivateKeyPath { get; set; }

        /// <summary>Last values typed by the user (paths, project names...), by key, e.g. "Hardware:LastProject".</summary>
        public Dictionary<string, string> Remembered { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Environment variable that overrides the settings file location (tests, portable use).</summary>
        public const string SettingsPathVariable = "TIAO_SETTINGS";

        [JsonIgnore]
        public static string FilePath
        {
            get
            {
                string? overridePath = Environment.GetEnvironmentVariable(SettingsPathVariable);
                if (!string.IsNullOrWhiteSpace(overridePath))
                    return overridePath!;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TIAO", "settings.json");
            }
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        public static TiaoSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    TiaoSettings? loaded = JsonSerializer.Deserialize<TiaoSettings>(File.ReadAllText(FilePath), JsonOptions);
                    if (loaded != null)
                    {
                        loaded.Remembered = new Dictionary<string, string>(
                            loaded.Remembered ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
                        return loaded;
                    }
                }
            }
            catch (Exception)
            {
                // A broken settings file must not stop the app: fall back to defaults.
            }
            return new TiaoSettings();
        }

        /// <summary>Writes the file (creates the folder). Throws on I/O errors so callers can report them.</summary>
        public void Save()
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }

        public string? GetRemembered(string key) =>
            Remembered.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

        public void Remember(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                Remembered.Remove(key);
            else
                Remembered[key] = value!;
        }
    }
}
