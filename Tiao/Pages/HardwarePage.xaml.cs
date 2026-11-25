using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    public partial class HardwarePage : UserControl, IProjectAware
    {
        private readonly IShell _shell;
        private string _autoName = string.Empty;

        public HardwarePage(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
            PageSupport.Remember(shell, SourceBox, "Hardware:Source");
            PageSupport.Remember(shell, CatalogBox, "Hardware:BaseCatalog");
            PageSupport.Remember(shell, GoldenCheck, "Hardware:Golden", true);
            PageSupport.Remember(shell, TargetBox, "Hardware:Target",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Automation"));
            _autoName = PageSupport.ProjectNameFor(SourceBox.Text);
            NameBox.Text = _autoName;

            PageSupport.Remember(shell, WorkbookBox, "Hardware:Workbook");
            PageSupport.Remember(shell, ReferenceAmlBox, "Hardware:ReferenceAml");
            PageSupport.Remember(shell, AxisStartBox, "Hardware:AxisStart", "800");
            PageSupport.Remember(shell, SafetyStartBox, "Hardware:SafetyStart", "500");
            _autoWorkbookName = WorkbookProjectName(WorkbookBox.Text);
            WorkbookNameBox.Text = _autoWorkbookName;
        }

        private string _autoWorkbookName = string.Empty;

        public void OnProjectChanged(string? project)
        {
            if (project == null)
            {
                FromBox.Text = "(select a project in the header)";
                GenerateButton.IsEnabled = false;
                return;
            }
            string db = TiaoPaths.HardwareDb(project);
            bool exists = File.Exists(db);
            FromBox.Text = exists ? db : $"{project}: no hardware database yet";
            GenerateButton.IsEnabled = exists && !_shell.IsBusy;
            if (NewNameBox.Text.Trim().Length == 0 || NewNameBox.Tag as string != project)
            {
                NewNameBox.Text = project + "_NEW";
                NewNameBox.Tag = project;
            }
            string golden = TiaoPaths.HardwareGoldenAml(project);
            GoldenAuto.Content = File.Exists(golden) && new FileInfo(golden).Length > 0
                ? $"{project}.aml"
                : File.Exists(golden)
                    ? $"{project}.aml is empty: the approved catalog's GSD devices"
                    : "No project golden: the approved catalog's GSD devices";
        }

        public void OnBusyChanged(bool busy)
        {
            ExtractButton.IsEnabled = !busy;
            ImportWorkbookButton.IsEnabled = !busy;
            CheckWorkbookButton.IsEnabled = !busy;
            GenerateButton.IsEnabled = !busy && _shell.CurrentProject != null && File.Exists(TiaoPaths.HardwareDb(_shell.CurrentProject));
        }

        // The project name follows the TIA file until the user types another one.
        private void SourceBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string name = PageSupport.ProjectNameFor(SourceBox.Text);
            if (NameBox.Text == _autoName)
                NameBox.Text = name;
            _autoName = name;
            ExtractHint.Text = name.Length > 0 && File.Exists(SafeHardwareDb(name))
                ? $"{name} already has a hardware database: it is replaced (the old one is kept as .bak)."
                : string.Empty;
        }

        private void BrowseSource_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(SourceBox, PageSupport.TiaProjectFilter, "TIA project to extract");

        private void BrowseCatalog_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(CatalogBox, "Catalog (*.db;*.csv)|*.db;*.csv", "Base catalog");

        private void BrowseTarget_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFolder(TargetBox, "Folder for the new TIA project");

        private async void Extract_Click(object sender, RoutedEventArgs e)
        {
            string source = SourceBox.Text.Trim();
            if (!PageSupport.Require(this, source, "the TIA project to extract"))
                return;
            string name = NameBox.Text.Trim();
            var args = new List<string> { "--extract-hardware", source };
            if (name.Length > 0)
                args.Add("--name=" + name);
            if (CatalogBox.Text.Trim().Length > 0)
                args.Add("--catalog=" + CatalogBox.Text.Trim());
            if (GoldenCheck.IsChecked != true)
                args.Add("--no-golden");

            int? code = await _shell.RunEngineAsync($"Extract hardware of {Path.GetFileName(source)}", args.ToArray());
            if (code == 0)
                _shell.SelectProject(name.Length > 0 ? name : PageSupport.ProjectNameFor(source));
        }

        private async void Generate_Click(object sender, RoutedEventArgs e)
        {
            string? project = _shell.CurrentProject;
            if (project == null)
                return;
            string target = TargetBox.Text.Trim();
            string newName = NewNameBox.Text.Trim();
            if (!PageSupport.Require(this, target, "the target folder") || !PageSupport.Require(this, newName, "the new project name"))
                return;
            if (Directory.Exists(Path.Combine(target, newName)) && Directory.EnumerateFileSystemEntries(Path.Combine(target, newName)).Any())
            {
                MessageBox.Show(Window.GetWindow(this), $"{Path.Combine(target, newName)} already exists and is not empty.", App.Title);
                return;
            }
            var args = new List<string> { "--generate-hardware", project, target, newName };
            if (GoldenNone.IsChecked == true)
                args.Add("--no-golden");
            await _shell.RunEngineAsync($"Generate TIA project {newName} from {project}", args.ToArray());
        }

        // ---------------------------------------------------------------- engineering workbook

        // The project name follows the workbook until the user types another one.
        private void WorkbookBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string name = WorkbookProjectName(WorkbookBox.Text);
            if (WorkbookNameBox.Text == _autoWorkbookName)
                WorkbookNameBox.Text = name;
            _autoWorkbookName = name;
            WorkbookHint.Text = name.Length > 0 && File.Exists(SafeHardwareDb(name))
                ? $"{name} already has a hardware database: it is replaced (the old one is kept as .bak)."
                : string.Empty;
        }

        private void BrowseWorkbook_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(WorkbookBox, "Excel workbook (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|All files (*.*)|*.*", "Electrical-engineering workbook");

        private void BrowseReferenceAml_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(ReferenceAmlBox, "AML (*.aml)|*.aml", "Reference AML (golden of a template project)");

        private async void CheckWorkbook_Click(object sender, RoutedEventArgs e) => await ImportWorkbook(dryRun: true);

        private async void ImportWorkbook_Click(object sender, RoutedEventArgs e) => await ImportWorkbook(dryRun: false);

        private async Task ImportWorkbook(bool dryRun)
        {
            string workbook = WorkbookBox.Text.Trim();
            if (!PageSupport.Require(this, workbook, "the workbook to import"))
                return;
            string name = WorkbookNameBox.Text.Trim();
            if (name.Length == 0)
                name = WorkbookProjectName(workbook);
            if (!PageSupport.Require(this, name, "the project name"))
                return;
            if (!TryByte(AxisStartBox, "the first byte of the axis process data", out string axis)
                || !TryByte(SafetyStartBox, "the first byte of the axis PROFIsafe modules", out string safety))
                return;

            var args = new List<string> { "--import-engineering", workbook, name, "--axis-start=" + axis, "--safety-start=" + safety };
            if (ReferenceAmlBox.Text.Trim().Length > 0)
                args.Add("--reference-aml=" + ReferenceAmlBox.Text.Trim());
            if (dryRun)
                args.Add("--dry-run");
            else
                args.Add("--csv=" + TiaoPaths.CsvProjectDir(name));

            string title = dryRun ? $"Check workbook {Path.GetFileName(workbook)}" : $"Import workbook {Path.GetFileName(workbook)} into {name}";
            int? code = await _shell.RunEngineAsync(title, args.ToArray());
            if (code == 0 && !dryRun)
                _shell.SelectProject(name);
        }

        /// <summary>A byte number, or empty = "tia" (TIA assigns the addresses).</summary>
        private bool TryByte(TextBox box, string what, out string value)
        {
            string text = box.Text.Trim();
            value = text.Length == 0 ? "tia" : text;
            if (text.Length == 0 || (int.TryParse(text, out int n) && n >= 0))
                return true;
            MessageBox.Show(Window.GetWindow(this), $"Enter a byte number for {what}, or leave it empty for TIA to assign them.",
                App.Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        /// <summary>Project name for a workbook: its file name without extension (ENGINYERIA.xlsx → ENGINYERIA).</summary>
        private static string WorkbookProjectName(string path) =>
            path.Trim().Length == 0 ? string.Empty : PageSupport.ProjectNameFor(Path.GetFileNameWithoutExtension(path.Trim()));

        private static string SafeHardwareDb(string name)
        {
            try
            {
                return TiaoPaths.HardwareDb(name);
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }
    }
}
