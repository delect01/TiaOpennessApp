using System.IO;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    /// <summary>
    /// Chooses an approved block package for the current project's program (ROADMAP B3) and shows what
    /// adding it changes. The page then runs <c>--add-block-package</c> with the chosen options.
    /// </summary>
    public partial class AddBlockPackageWindow : Window
    {
        private readonly string _programDir;
        private readonly ApprovedCatalog? _catalog;
        private readonly List<string> _devices = new();
        private bool _loading = true;

        public AddBlockPackageWindow(string project, string catalogRoot)
        {
            InitializeComponent();
            Title = $"Add block package to {project}";
            _programDir = TiaoPaths.ProgramProjectDir(project);

            if (File.Exists(ProgramDbService.DbPathOf(_programDir)))
            {
                try
                {
                    _devices = ProgramDbService.Read(_programDir).Blocks.Select(b => b.Device)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
                {
                    PreviewBox.Text = "Cannot read the program: " + ex.Message;
                }
            }
            PlcBox.ItemsSource = _devices;
            if (_devices.Count == 1)
                PlcBox.SelectedIndex = 0;

            try
            {
                _catalog = ApprovedCatalog.Load(catalogRoot);
                CatalogText.Text = $"Approved catalog {catalogRoot}  —  version {_catalog.Version}, " +
                                   $"{_catalog.BlockPackages.Count} block package(s) (signature OK).";
                PackageList.ItemsSource = _catalog.BlockPackages.OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(p => new PackageItem(p)).ToList();
                if (_catalog.BlockPackages.Count == 0)
                    PreviewBox.Text = "The approved catalog has no block packages yet.";
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
                                       || ex is InvalidOperationException)
            {
                CatalogText.Text = $"Approved catalog {catalogRoot}  —  NOT USABLE: {ex.Message.Replace(Environment.NewLine, " ")}";
            }
            _loading = false;
        }

        /// <summary>Chosen options, set when the window closes with OK.</summary>
        public string PackageId { get; private set; } = string.Empty;
        public string Device { get; private set; } = string.Empty;
        public string Group { get; private set; } = string.Empty;
        public bool Replace { get; private set; }

        private BlockPackageDefinition? Selected => (PackageList.SelectedItem as PackageItem)?.Package;

        private void PackageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            BlockPackageDefinition? p = Selected;
            DescriptionText.Text = p == null ? string.Empty
                : $"{p.Name}\n{p.Description}\nRoots: {string.Join(", ", p.Roots)}\nTaken from PLC {p.SourcePlc}".Trim();
            // A project without a program: propose the PLC the package was made in.
            if (p != null && _devices.Count == 0 && string.IsNullOrWhiteSpace(PlcBox.Text))
                PlcBox.Text = p.SourcePlc;
            UpdatePreview();
        }

        private void Option_Changed(object sender, RoutedEventArgs e) => UpdatePreview();

        private void UpdatePreview()
        {
            if (_loading)
                return;
            AddButton.IsEnabled = false;
            BlockPackageDefinition? p = Selected;
            if (p == null || _catalog == null)
                return;
            try
            {
                PackageInstallPlan plan = BlockPackageInstallService.Plan(_programDir, _catalog, p.Id,
                    PlcBox.Text.Trim(), GroupBox.Text.Trim(), ReplaceCheck.IsChecked == true);
                var lines = new List<string>
                {
                    $"{p.Id} v{p.Version} → PLC {(plan.Device.Length == 0 ? "?" : plan.Device)}" +
                    (plan.ProgramExists ? string.Empty : "  (the project has no program yet: one is created)"),
                    string.Empty,
                };
                lines.AddRange(BlockPackageInstallService.Describe(plan));
                lines.Add(string.Empty);
                lines.Add(!plan.CanApply ? "Cannot be added: see the errors above."
                          : plan.Changes == 0 ? "The program already has this version of the package."
                          : $"{plan.Changes} change(s). The current program is kept as Program.bak.");
                PreviewBox.Text = string.Join(Environment.NewLine, lines);
                AddButton.IsEnabled = plan.CanApply && plan.Changes > 0;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is InvalidDataException
                                       || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.Xml.XmlException)
            {
                PreviewBox.Text = "ERROR: " + ex.Message;
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            UpdatePreview(); // the PLC box may still have the focus
            if (!AddButton.IsEnabled || Selected == null)
                return;
            PackageId = Selected.Id;
            Device = PlcBox.Text.Trim();
            Group = GroupBox.Text.Trim();
            Replace = ReplaceCheck.IsChecked == true;
            DialogResult = true;
        }

        private sealed class PackageItem
        {
            public PackageItem(BlockPackageDefinition package) => Package = package;
            public BlockPackageDefinition Package { get; }
            public override string ToString() =>
                $"{Package.Id}  v{Package.Version}" + (Package.Name == Package.Id || string.IsNullOrEmpty(Package.Name) ? "" : $"  —  {Package.Name}");
        }
    }
}
