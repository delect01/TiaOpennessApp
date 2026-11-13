using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    public partial class ConversionsPage : UserControl, IProjectAware
    {
        private readonly IShell _shell;
        private string? _project;

        public ConversionsPage(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
        }

        public void OnProjectChanged(string? project)
        {
            _project = project;
            ProjectHeader.Text = project == null ? "Project (select one in the header)" : $"Project {project}";
            FolderBox.Text = project == null ? string.Empty : TiaoPaths.CsvProjectDir(project);
            UpdateState();
        }

        public void OnBusyChanged(bool busy) => UpdateState();

        private void UpdateState()
        {
            bool idle = !_shell.IsBusy && _project != null;
            bool hasHw = _project != null && File.Exists(TiaoPaths.HardwareDb(_project));
            bool hasPrg = _project != null && File.Exists(TiaoPaths.ProgramBlocksDb(_project));
            string folder = FolderBox.Text.Trim();
            bool hasHwCsv = folder.Length > 0 && File.Exists(Path.Combine(folder, "Devices.csv"));
            bool hasPrgCsv = folder.Length > 0 && File.Exists(Path.Combine(folder, "Blocks.csv"));

            HwToCsvButton.IsEnabled = idle && hasHw;
            PrgToCsvButton.IsEnabled = idle && hasPrg;
            CsvToHwButton.IsEnabled = idle && hasHwCsv;
            CsvToPrgButton.IsEnabled = idle && hasPrgCsv;
            StateText.Text = _project == null
                ? string.Empty
                : $"Hardware .db: {(hasHw ? "yes" : "no")}   ProgramBlocks.db: {(hasPrg ? "yes" : "no")}   " +
                  $"Hardware CSV: {(hasHwCsv ? "yes" : "no")}   Blocks.csv: {(hasPrgCsv ? "yes" : "no")}";
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            if (PageSupport.BrowseFolder(FolderBox, "CSV folder"))
                UpdateState();
        }

        private void Default_Click(object sender, RoutedEventArgs e) => OnProjectChanged(_project);

        private void Open_Click(object sender, RoutedEventArgs e) => PageSupport.OpenFolder(FolderBox.Text.Trim());

        private async void HwToCsv_Click(object sender, RoutedEventArgs e) =>
            await Run("Hardware → CSV", "--hardware-to-csv", _project!, FolderBox.Text.Trim());

        private async void PrgToCsv_Click(object sender, RoutedEventArgs e) =>
            await Run("Program → CSV", "--program-to-csv", _project!, FolderBox.Text.Trim());

        private async void CsvToHw_Click(object sender, RoutedEventArgs e)
        {
            if (Confirm("hardware database"))
                await Run("CSV → Hardware", "--csv-to-hardware", FolderBox.Text.Trim(), _project!);
        }

        private async void CsvToPrg_Click(object sender, RoutedEventArgs e)
        {
            if (Confirm("program (ProgramBlocks.db and XML folders)"))
                await Run("CSV → Program", "--csv-to-program", FolderBox.Text.Trim(), _project!);
        }

        private bool Confirm(string what) =>
            MessageBox.Show(Window.GetWindow(this),
                $"Replace the {what} of {_project} with the content of\n{FolderBox.Text.Trim()}?\n\nThe current one is kept as a backup (.bak).",
                App.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        private async Task Run(string title, params string[] args)
        {
            await _shell.RunEngineAsync($"{title} ({_project})", args);
            UpdateState();
        }
    }
}
