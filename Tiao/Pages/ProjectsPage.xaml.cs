using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    public partial class ProjectsPage : UserControl, IProjectAware
    {
        private readonly IShell _shell;
        private bool _syncing;

        public ProjectsPage(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
        }

        public void OnProjectChanged(string? project)
        {
            Reload();
            _syncing = true;
            ProjectsGrid.SelectedItem = ProjectsGrid.Items.Cast<ProjectRow>()
                .FirstOrDefault(r => string.Equals(r.Name, project, StringComparison.OrdinalIgnoreCase));
            _syncing = false;
            OpenProjectButton.IsEnabled = project != null;
        }

        public void OnBusyChanged(bool busy) => LegacyPanel.IsEnabled = !busy;

        private void Reload()
        {
            string root = TiaoPaths.ResolveRoot(_shell.Settings);
            RootBox.Text = root;
            RootSourceText.Text = Directory.Exists(root)
                ? $"From: {TiaoPaths.RootSource(_shell.Settings)}"
                : $"From: {TiaoPaths.RootSource(_shell.Settings)} — the folder does not exist yet (it is created by the first extraction).";

            List<string> legacy = Directory.Exists(root) ? TiaoLayoutMigration.FindLegacyFolders(root) : new List<string>();
            LegacyPanel.Visibility = legacy.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LegacyText.Text = $"Data in the old layout ({string.Join(", ", legacy)} at the root). Move it into project folders:";

            ProjectsGrid.ItemsSource = TiaoPaths.ListProjects().Select(ProjectRow.Read).ToList();
        }

        private void ProjectsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_syncing && ProjectsGrid.SelectedItem is ProjectRow row)
                _shell.SelectProject(row.Name);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => _shell.RefreshProjects();

        private void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            if (_shell.CurrentProject != null)
                PageSupport.OpenFolder(TiaoPaths.ProjectDir(_shell.CurrentProject));
        }

        private void ChangeRoot_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Data root (folder that holds Catalog and the project folders)" };
            if (Directory.Exists(RootBox.Text))
                dialog.InitialDirectory = RootBox.Text;
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            _shell.Settings.DataRoot = dialog.FolderName;
            _shell.SaveSettings();
            _shell.RefreshProjects();
        }

        private void DefaultRoot_Click(object sender, RoutedEventArgs e)
        {
            _shell.Settings.DataRoot = null;
            _shell.SaveSettings();
            _shell.RefreshProjects();
        }

        private void OpenRoot_Click(object sender, RoutedEventArgs e) => PageSupport.OpenFolder(RootBox.Text);

        private async void Migrate_Click(object sender, RoutedEventArgs e)
        {
            int? dry = await _shell.RunEngineAsync("Migrate layout (preview)", "--migrate-layout", "--dry-run");
            if (dry == null)
                return;
            if (MessageBox.Show(Window.GetWindow(this), "The log shows what will be moved. Nothing is overwritten.\n\nMove it now?",
                    App.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await _shell.RunEngineAsync("Migrate layout", "--migrate-layout");
            _shell.RefreshProjects();
        }

        private sealed class ProjectRow
        {
            public string Name { get; private set; } = string.Empty;
            public string Hardware { get; private set; } = string.Empty;
            public string Program { get; private set; } = string.Empty;
            public string Link { get; private set; } = string.Empty;
            public string Catalog { get; private set; } = string.Empty;
            public string Csv { get; private set; } = string.Empty;
            public string Changed { get; private set; } = string.Empty;

            public static ProjectRow Read(string name)
            {
                var row = new ProjectRow { Name = name };
                string hw = TiaoPaths.HardwareDb(name);
                row.Hardware = File.Exists(hw)
                    ? "✓ db" + (File.Exists(TiaoPaths.HardwareGoldenAml(name)) && new FileInfo(TiaoPaths.HardwareGoldenAml(name)).Length > 0 ? " + golden" : string.Empty)
                    : "—";
                string program = TiaoPaths.ProgramBlocksDb(name);
                row.Program = File.Exists(program) ? "✓ ProgramBlocks.db" : "—";
                row.Link = ReadLink(name, program);
                row.Catalog = ReadCatalog(name);
                string csv = TiaoPaths.CsvProjectDir(name);
                int csvFiles = Directory.Exists(csv) ? Directory.GetFiles(csv, "*.csv").Length : 0;
                row.Csv = csvFiles > 0 ? $"✓ {csvFiles} file(s)" : "—";
                DateTime changed = Directory.GetLastWriteTime(TiaoPaths.ProjectDir(name));
                foreach (string file in new[] { hw, program })
                    if (File.Exists(file) && File.GetLastWriteTime(file) > changed)
                        changed = File.GetLastWriteTime(file);
                row.Changed = changed.ToString("yyyy-MM-dd HH:mm");
                return row;
            }

            /// <summary>Whether the program's PLCs are in the hardware of the same project (see project.json).</summary>
            private static string ReadLink(string name, string program)
            {
                if (!File.Exists(program))
                    return "—";
                try
                {
                    ProgramLinkCheck check = ProjectManifest.CheckProgramLink(TiaoPaths.ProgramProjectDir(name));
                    if (check.Warnings.Count > 0)
                        return "⚠ no hardware db";
                    return check.Ok ? "✓ PLCs in hardware" : $"✗ {check.Errors.Count} PLC(s) missing";
                }
                catch (Exception)
                {
                    // A database that cannot be read shows as such; the grid must still load.
                    return "? unreadable";
                }
            }

            /// <summary>Catalog version recorded in project.json (written by the last change to the project).</summary>
            private static string ReadCatalog(string name)
            {
                try
                {
                    return ProjectManifest.Read(name)?.CatalogVersion ?? "—";
                }
                catch (Exception ex) when (ex is IOException || ex is System.Text.Json.JsonException)
                {
                    return "?";
                }
            }
        }
    }
}
