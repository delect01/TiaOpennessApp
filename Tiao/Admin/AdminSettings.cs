using TiaOpennessApp.Services;

namespace Tiao.Admin
{
    /// <summary>
    /// The catalog administrator's last-used values, kept in the shared TIAO settings
    /// (%AppData%\TIAO\settings.json). The approved catalog folder and the private key are the
    /// shared settings themselves (the editor and the Admin mode use them too).
    /// </summary>
    public sealed class AdminSettings
    {
        private readonly IShell _shell;

        public AdminSettings(IShell shell) => _shell = shell;

        private TiaoSettings S => _shell.Settings;

        /// <summary>Catalog source .db being edited (default Catalog\Catalog.db).</summary>
        public string? SourcePath
        {
            get => S.GetRemembered("Admin:SourcePath");
            set => S.Remember("Admin:SourcePath", value);
        }

        /// <summary>Approved catalog folder on the network share (shared with the editor).</summary>
        public string? ShareRoot
        {
            get => S.ApprovedCatalogRoot;
            set => S.ApprovedCatalogRoot = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        /// <summary>Private catalog key (also turns on the Admin mode).</summary>
        public string? PrivateKey
        {
            get => S.PrivateKeyPath;
            set => S.PrivateKeyPath = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        public string? ExtraFiles
        {
            get => S.GetRemembered("Admin:ExtraFiles");
            set => S.Remember("Admin:ExtraFiles", value);
        }

        /// <summary>Last export folder or project .db used to derive a kit.</summary>
        public string? KitSource
        {
            get => S.GetRemembered("Admin:KitSource");
            set => S.Remember("Admin:KitSource", value);
        }

        public void Save() => _shell.SaveSettings();
    }
}
