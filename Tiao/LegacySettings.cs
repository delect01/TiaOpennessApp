using System.IO;
using System.Text.Json;
using TiaOpennessApp.Services;

namespace Tiao
{
    /// <summary>
    /// One-time import of the settings of the separate apps that TIAO replaces
    /// (%AppData%\TiaTopologyEditor and %AppData%\TiaCatalogAdmin): approved catalog folder,
    /// private key and the admin's last paths. Values already in the TIAO settings win.
    /// </summary>
    public static class LegacySettings
    {
        private const string DoneKey = "App:LegacySettingsImported";

        public static bool ImportOnce(TiaoSettings settings)
        {
            if (settings.GetRemembered(DoneKey) != null)
                return false;
            settings.Remember(DoneKey, "1");

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Dictionary<string, string> editor = Read(Path.Combine(appData, "TiaTopologyEditor", "settings.json"));
            Dictionary<string, string> admin = Read(Path.Combine(appData, "TiaCatalogAdmin", "settings.json"));

            settings.ApprovedCatalogRoot ??= Value(admin, "ShareRoot") ?? Value(editor, "CatalogRoot");
            settings.PrivateKeyPath ??= Value(admin, "PrivateKey");
            foreach ((string from, string to) in new[] { ("SourcePath", "Admin:SourcePath"), ("ExtraFiles", "Admin:ExtraFiles"), ("KitSource", "Admin:KitSource") })
                if (settings.GetRemembered(to) == null && Value(admin, from) is string value)
                    settings.Remember(to, value);
            return true;
        }

        private static string? Value(Dictionary<string, string> values, string key) =>
            values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

        private static Dictionary<string, string> Read(string file)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(file))
                    return values;
                using JsonDocument json = JsonDocument.Parse(File.ReadAllText(file));
                foreach (JsonProperty property in json.RootElement.EnumerateObject())
                    if (property.Value.ValueKind == JsonValueKind.String)
                        values[property.Name] = property.Value.GetString()!;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                // Old settings are a convenience only.
            }
            return values;
        }
    }
}
