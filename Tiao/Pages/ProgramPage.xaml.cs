using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    public partial class ProgramPage : UserControl, IProjectAware
    {
        private readonly IShell _shell;
        private string _autoName = string.Empty;
        private bool _hasProgram;

        public ProgramPage(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
            PageSupport.Remember(shell, SourceBox, "Program:Source");
            PageSupport.Remember(shell, DeviceBox, "Program:Device");
            PageSupport.Remember(shell, TemplateBox, "Program:Template");
            PageSupport.Remember(shell, TargetBox, "Program:Target",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Automation"));
            PageSupport.Remember(shell, OverrideCheck, "Program:Override", false);
            PageSupport.Remember(shell, CompileCheck, "Program:Compile", true);
            _autoName = PageSupport.ProjectNameFor(SourceBox.Text);
            NameBox.Text = _autoName;
        }

        public void OnProjectChanged(string? project)
        {
            ForceCheck.IsChecked = false; // never carried over from another project
            if (project == null)
            {
                _hasProgram = false;
                CurrentHeader.Text = "Program of the selected project";
                SummaryText.Text = "Select a project in the header.";
            }
            else
            {
                CurrentHeader.Text = $"Program of {project}";
                string dir = TiaoPaths.ProgramProjectDir(project);
                _hasProgram = File.Exists(TiaoPaths.ProgramBlocksDb(project));
                SummaryText.Text = _hasProgram ? Summary(dir) : $"{project} has no program yet: extract it above.";
                if (NewNameBox.Tag as string != project)
                {
                    NewNameBox.Text = project + "_PROGRAM";
                    NewNameBox.Tag = project;
                }
            }
            OnBusyChanged(_shell.IsBusy);
        }

        public void OnBusyChanged(bool busy)
        {
            ExtractButton.IsEnabled = !busy;
            InfoButton.IsEnabled = GenerateButton.IsEnabled = !busy && _hasProgram;
            OpenButton.IsEnabled = _hasProgram;
            AddPackageButton.IsEnabled = !busy && _shell.CurrentProject != null;
        }

        private static string Summary(string programDir)
        {
            try
            {
                ProgramDbContent content = ProgramDbService.Read(programDir);
                var kinds = content.Blocks.GroupBy(b => string.IsNullOrEmpty(b.Kind) ? "Block" : b.Kind)
                    .Select(g => $"{g.Count()} {Plural(g.Key)}");
                var plcs = content.Blocks.Select(b => b.Device).Distinct(StringComparer.OrdinalIgnoreCase);
                content.Info.TryGetValue(ProgramDbService.InfoKeys.CreatedUtc, out string? created);
                content.Info.TryGetValue(ProgramDbService.InfoKeys.Source, out string? source);
                string when = DateTime.TryParse(created, out DateTime t) ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "?";
                var packages = content.Blocks.Where(b => !string.IsNullOrEmpty(b.PackageId))
                    .Select(b => $"{b.PackageId} v{b.PackageVersion}").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return $"{string.Join(", ", kinds)} in PLC {string.Join(", ", plcs)}.\nUpdated {when} from {source}." +
                       (packages.Count > 0 ? $"\nApproved block packages: {string.Join(", ", packages)}." : string.Empty);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                return "Cannot read ProgramBlocks.db: " + ex.Message;
            }
        }

        private static string Plural(string kind) => kind switch
        {
            "Type" => "PLC data types",
            "TagTable" => "tag tables",
            _ => "blocks",
        };

        private void SourceBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string name = PageSupport.ProjectNameFor(SourceBox.Text);
            if (NameBox.Text == _autoName)
                NameBox.Text = name;
            _autoName = name;
            bool exists;
            try
            {
                exists = name.Length > 0 && File.Exists(TiaoPaths.ProgramBlocksDb(name));
            }
            catch (ArgumentException)
            {
                exists = false;
            }
            ExtractHint.Text = exists ? $"{name} already has a program: it is replaced (the old one is kept as Program.bak)." : string.Empty;
        }

        private void BrowseSource_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(SourceBox, PageSupport.TiaProjectFilter, "TIA project to extract");

        private void BrowseTemplate_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFile(TemplateBox, PageSupport.TiaProjectFilter, "Template TIA project (with the hardware)");

        private void BrowseTarget_Click(object sender, RoutedEventArgs e) =>
            PageSupport.BrowseFolder(TargetBox, "Folder for the new TIA project");

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if (_shell.CurrentProject != null)
                PageSupport.OpenFolder(TiaoPaths.ProgramProjectDir(_shell.CurrentProject));
        }

        private async void Extract_Click(object sender, RoutedEventArgs e)
        {
            string source = SourceBox.Text.Trim();
            if (!PageSupport.Require(this, source, "the TIA project to extract"))
                return;
            string name = NameBox.Text.Trim();
            var args = new List<string> { "--extract-program", source };
            if (name.Length > 0)
                args.Add("--name=" + name);
            if (DeviceBox.Text.Trim().Length > 0)
                args.Add("--device=" + DeviceBox.Text.Trim());
            int? code = await _shell.RunEngineAsync($"Extract program of {Path.GetFileName(source)}", args.ToArray());
            if (code == 0)
                _shell.SelectProject(name.Length > 0 ? name : PageSupport.ProjectNameFor(source));
        }

        private async void AddPackage_Click(object sender, RoutedEventArgs e)
        {
            string? project = _shell.CurrentProject;
            if (project == null)
                return;
            string? catalog = _shell.Settings.ApprovedCatalogRoot;
            if (string.IsNullOrWhiteSpace(catalog))
            {
                MessageBox.Show(Window.GetWindow(this), "Set the approved catalog folder in Settings first.", App.Title);
                return;
            }
            var dialog = new AddBlockPackageWindow(project, catalog!) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true)
                return;
            var args = new List<string> { "--add-block-package", project, dialog.PackageId, "--catalog=" + catalog };
            if (dialog.Device.Length > 0)
                args.Add("--device=" + dialog.Device);
            if (dialog.Group.Length > 0)
                args.Add("--group=" + dialog.Group);
            if (dialog.Replace)
                args.Add("--replace");
            await _shell.RunEngineAsync($"Add block package {dialog.PackageId} to {project}", args.ToArray());
            OnProjectChanged(project); // refresh the summary
        }

        private async void Info_Click(object sender, RoutedEventArgs e)
        {
            if (_shell.CurrentProject != null)
                await _shell.RunEngineAsync($"Program of {_shell.CurrentProject}", "--program-info", _shell.CurrentProject);
        }

        private async void Generate_Click(object sender, RoutedEventArgs e)
        {
            string? project = _shell.CurrentProject;
            if (project == null)
                return;
            string template = TemplateBox.Text.Trim();
            string target = TargetBox.Text.Trim();
            string newName = NewNameBox.Text.Trim();
            if (!PageSupport.Require(this, template, "the template TIA project")
                || !PageSupport.Require(this, target, "the target folder")
                || !PageSupport.Require(this, newName, "the new project name"))
                return;
            if (Directory.Exists(Path.Combine(target, newName)) && Directory.EnumerateFileSystemEntries(Path.Combine(target, newName)).Any())
            {
                MessageBox.Show(Window.GetWindow(this), $"{Path.Combine(target, newName)} already exists and is not empty.", App.Title);
                return;
            }
            var args = new List<string> { "--generate-program", project, template, target, newName };
            if (OverrideCheck.IsChecked == true)
                args.Add("--override");
            if (CompileCheck.IsChecked != true)
                args.Add("--no-compile");
            if (ForceCheck.IsChecked == true)
                args.Add("--force");
            await _shell.RunEngineAsync($"Generate program of {project} into {newName}", args.ToArray());
        }
    }
}
