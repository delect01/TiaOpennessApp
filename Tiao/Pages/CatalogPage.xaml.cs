using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    public partial class CatalogPage : UserControl, IProjectAware
    {
        private const string CatalogKey = "Catalog:Name";
        private readonly IShell _shell;

        public CatalogPage(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
            PageSupport.Remember(shell, SourceBox, "Catalog:Source");
            Reload();
        }

        public void OnProjectChanged(string? project) => Reload(); // the data root may have changed

        public void OnBusyChanged(bool busy) => ExtractButton.IsEnabled = !busy;

        private void Reload()
        {
            string dir = TiaoPaths.CatalogDir;
            var rows = new List<CatalogRow>();
            if (Directory.Exists(dir))
                foreach (string file in Directory.GetFiles(dir, "*" + TiaoPaths.DbExtension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    rows.Add(CatalogRow.Read(file));
            CatalogsGrid.ItemsSource = rows;

            string current = CatalogBox.Text.Trim().Length > 0 ? CatalogBox.Text.Trim() : _shell.Settings.GetRemembered(CatalogKey) ?? "Catalog";
            CatalogBox.ItemsSource = rows.Select(r => r.Name).ToList();
            CatalogBox.Text = current;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

        private void Open_Click(object sender, RoutedEventArgs e) => PageSupport.OpenFolder(TiaoPaths.CatalogDir);

        private void BrowseSource_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(SourceBox, PageSupport.TiaProjectFilter, "TIA project with the hardware types");

        private async void Extract_Click(object sender, RoutedEventArgs e)
        {
            string source = SourceBox.Text.Trim();
            string catalog = CatalogBox.Text.Trim();
            if (!PageSupport.Require(this, source, "the TIA project") || !PageSupport.Require(this, catalog, "the catalog name"))
                return;
            _shell.Settings.Remember(CatalogKey, catalog);
            _shell.SaveSettings();
            await _shell.RunEngineAsync($"Add types of {Path.GetFileName(source)} to {catalog}", "--extract-catalog", source, catalog);
            Reload();
        }

        private sealed class CatalogRow
        {
            public string Name { get; private set; } = string.Empty;
            public string Types { get; private set; } = string.Empty;
            public string Kits { get; private set; } = string.Empty;
            public string Changed { get; private set; } = string.Empty;

            public static CatalogRow Read(string file)
            {
                var row = new CatalogRow
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    Changed = File.GetLastWriteTime(file).ToString("yyyy-MM-dd HH:mm"),
                };
                try
                {
                    using var db = CatalogDatabase.OpenReadOnly(file);
                    row.Types = CatalogDatabase.LoadTypes(db).Count.ToString();
                    row.Kits = CatalogDatabase.GetSchemaVersion(db) >= 2 ? CatalogDatabase.LoadKits(db).Count.ToString() : "—";
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException || ex is IOException || ex is InvalidDataException)
                {
                    row.Types = "not a catalog";
                }
                return row;
            }
        }
    }
}
