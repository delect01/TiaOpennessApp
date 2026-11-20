using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using Tiao.Pages;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Database;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace Tiao.Editor
{
    /// <summary>
    /// Project editor (was TiaTopologyEditor): edits &lt;P&gt;\Hardware\&lt;P&gt;.db of the project selected in
    /// the header, only with kits of the signed approved catalog; free fields, I/O tags, rename,
    /// modules of modular kits; check and generation with the approved-catalog check.
    /// </summary>
    public partial class EditorView : UserControl, IProjectAware
    {
        public const string DefaultCatalogRoot = @"C:\TIA-Approved";

        private readonly IShell _shell;
        private string? _project;
        private string? _dbPath;
        private ApprovedCatalog? _catalog;
        private GenerationDocument _doc = new();
        private string? _device;

        public EditorView(IShell shell)
        {
            InitializeComponent();
            _shell = shell;
            if (string.IsNullOrWhiteSpace(_shell.Settings.ApprovedCatalogRoot))
                _shell.Settings.ApprovedCatalogRoot = DefaultCatalogRoot;
            LoadCatalog(null);
        }

        private string CatalogRoot => _shell.Settings.ApprovedCatalogRoot ?? DefaultCatalogRoot;

        // ------------------------------------------------------------------ shell

        public void OnProjectChanged(string? project)
        {
            _project = project;
            _dbPath = null;
            _doc = new GenerationDocument();
            _device = null;
            ProjectTree.Items.Clear();
            ShowDevice(null);
            ShowCheck(new List<CheckLine>(), "Check results");

            if (project == null)
            {
                ProjectText.Text = string.Empty;
                Status("Select a project in the header, or create a new one.");
            }
            else if (!File.Exists(TiaoPaths.HardwareDb(project)))
            {
                ProjectText.Text = project;
                Status($"{project} has no hardware database. Create a new project here, or extract the hardware of a TIA project (Hardware page, administrators).");
            }
            else
            {
                OpenProject(TiaoPaths.HardwareDb(project));
            }
            UpdateButtons();
        }

        public void OnBusyChanged(bool busy) => UpdateButtons();

        // ------------------------------------------------------------------ catalog

        /// <summary>Loads (and verifies with the built-in key) the catalog version a project uses, or the current one.</summary>
        private bool LoadCatalog(string? version)
        {
            _catalog = null;
            try
            {
                _catalog = ApprovedCatalog.Load(CatalogRoot, trustedKey: null, version: version);
                CatalogText.Text = $"{CatalogRoot}  —  version {_catalog.Version}, {_catalog.Kits.Count} kits (signature OK)";
                ThemeBrushes.Set(CatalogText, ThemeBrushes.SuccessKey);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                CatalogText.Text = $"{CatalogRoot}  —  NOT USABLE: {ex.Message.Replace(Environment.NewLine, " ")}";
                ThemeBrushes.Set(CatalogText, ThemeBrushes.ErrorKey);
                return false;
            }
            finally
            {
                UpdateButtons();
            }
        }

        private void BrowseCatalog_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Approved catalog folder (the one with current.txt)" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            _shell.Settings.ApprovedCatalogRoot = dialog.FolderName;
            _shell.SaveSettings();
            LoadCatalog(ProjectCatalogVersion());
        }

        // ------------------------------------------------------------------ project

        private void NewProject_Click(object sender, RoutedEventArgs e)
        {
            if (!LoadCatalog(null))
            {
                Status("A valid approved catalog is needed to create a project.", error: true);
                return;
            }
            var input = new InputWindow("New project",
                $"Name of the new project. It is created in {TiaoPaths.ResolveRoot(_shell.Settings)}\\<name>, " +
                $"with catalog v{_catalog!.Version}.", string.Empty) { Owner = Window.GetWindow(this) };
            if (input.ShowDialog() != true)
                return;
            try
            {
                string name = TiaoPaths.SafeName(input.Value);
                ProjectEditService.CreateEmptyDatabase(TiaoPaths.HardwareDb(name), _catalog!);
                _shell.SelectProject(name);
                Status($"New project {name} created with catalog v{_catalog!.Version}. Add the devices from the kits.");
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                Status(ex.Message, error: true);
            }
        }

        private void OpenProject(string dbPath)
        {
            try
            {
                using (ProjectDatabase.Open(dbPath)) { } // upgrade to the current schema
                SqliteConnection.ClearAllPools();
            }
            catch (Exception ex)
            {
                Status($"Cannot open '{dbPath}': {ex.Message}", error: true);
                return;
            }
            _dbPath = dbPath;
            LoadCatalog(ProjectCatalogVersion());
            Refresh();
            Status(ProjectCatalogVersion() == null
                ? "This project is not tied to an approved catalog version yet: use 'Link kits / approve'."
                : $"Project uses catalog v{ProjectCatalogVersion()}.");
        }

        private string? ProjectCatalogVersion()
        {
            if (_dbPath == null)
                return null;
            var reader = new DbGenerationReader(_dbPath);
            reader.Read();
            return reader.Info.TryGetValue(ProjectDatabase.InfoKeys.CatalogVersion, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        }

        private void LinkKits_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || !LoadCatalog(null))
                return;
            var (kits, approval) = ProjectEditService.LinkKitsAndApprove(_dbPath, _catalog!);
            var lines = new List<CheckLine>();
            lines.AddRange(kits.Assigned.Select(p => new CheckLine($"LINKED {p.Key} → kit {p.Value}", ThemeBrushes.Success)));
            lines.AddRange(kits.NotMatched.Select(p => CheckLine.Error($"{p.Key}: no kit — {p.Value}")));
            lines.AddRange(approval.Errors.Select(CheckLine.Error));
            lines.AddRange(approval.Warnings.Select(CheckLine.Warning));
            ShowCheck(lines, $"Link kits: {kits.Assigned.Count} linked, {kits.AlreadyLinked.Count} already linked, {kits.NotMatched.Count} without kit");
            LoadCatalog(ProjectCatalogVersion());
            Refresh(_device);
            Status(approval.IsApproved
                ? $"Approved against catalog v{approval.CatalogVersion}: the version is recorded in the project."
                : "NOT approved: see the list (devices without a kit need one from the administrator).", error: !approval.IsApproved);
        }

        private async void Generate_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _project == null || _catalog == null)
                return;
            ProjectCheckReport report = ProjectEditService.Check(_dbPath, _catalog);
            if (!report.CanGenerate)
            {
                Check_Click(sender, e);
                Status("The project has errors: fix them before generating (see the list).", error: true);
                return;
            }

            string lastTarget = _shell.Settings.GetRemembered("Editor:Target")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Automation");
            var folder = new OpenFolderDialog { Title = "Folder for the new TIA project", InitialDirectory = Directory.Exists(lastTarget) ? lastTarget : null };
            if (folder.ShowDialog(Window.GetWindow(this)) != true)
                return;
            var input = new InputWindow("Generate in TIA", $"Name of the new TIA project (created in {folder.FolderName}).", _project)
                { Owner = Window.GetWindow(this) };
            if (input.ShowDialog() != true)
                return;
            string target = Path.Combine(folder.FolderName, input.Value);
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                Status($"{target} already exists and is not empty.", error: true);
                return;
            }
            _shell.Settings.Remember("Editor:Target", folder.FolderName);
            _shell.SaveSettings();

            var args = new List<string> { "--generate-project-db", _dbPath, CatalogRoot, folder.FolderName, input.Value };
            string golden = TiaoPaths.HardwareGoldenAml(_project);
            // The project's own golden AML; without it the approved catalog's GSD devices AML is used.
            if (File.Exists(golden) && new FileInfo(golden).Length > 0)
                args.Add(golden);
            int? code = await _shell.RunEngineAsync($"Generate {input.Value} from {_project}", args.ToArray());
            Status(code == 0 ? $"TIA project generated: {target}" : "Generation did not finish OK: see the log.", error: code != 0);
        }

        private void Refresh(string? select = null)
        {
            if (_dbPath == null)
                return;
            _doc = new DbGenerationReader(_dbPath).Read().Document;
            ProjectText.Text = $"{Path.GetFileName(Path.GetDirectoryName(_dbPath))}  ({_doc.Devices.Count} devices)";
            ProjectText.ToolTip = _dbPath;
            BuildTree(select ?? _device);
            UpdateButtons();
        }

        private void BuildTree(string? select)
        {
            ProjectTree.Items.Clear();
            var bySubnet = _doc.Devices
                .GroupBy(d => _doc.Interfaces.FirstOrDefault(i => Same(i.Device, d.DeviceName) && i.Subnet.Length > 0)?.Subnet ?? "(no subnet)")
                .OrderBy(g => g.Key);

            foreach (var group in bySubnet)
            {
                var subnetNode = new TreeViewItem { Header = $"Subnet {group.Key}", IsExpanded = true, FontWeight = FontWeights.Bold };
                foreach (DeviceSpec device in group.OrderBy(d => d.DeviceName))
                {
                    string kit = string.IsNullOrWhiteSpace(device.KitId) ? "NO KIT" : device.KitId!;
                    var deviceNode = new TreeViewItem
                    {
                        Header = $"{device.DeviceName}   [{kit}]",
                        Tag = device.DeviceName,
                        FontWeight = FontWeights.Normal,
                        Foreground = string.IsNullOrWhiteSpace(device.KitId) ? ThemeBrushes.Error : ThemeBrushes.Normal,
                    };
                    foreach (ModuleSpec m in _doc.Modules.Where(m => Same(m.Device, device.DeviceName)).OrderBy(m => m.Slot ?? -1))
                        deviceNode.Items.Add(new TreeViewItem { Header = $"slot {m.Slot?.ToString() ?? "-"}  {m.ModuleName}  ({m.TypeKey})", Tag = device.DeviceName });
                    // GSD submodules have only I/Q ranges, no module row.
                    foreach (string gsd in _doc.ModuleAddresses.Where(a => Same(a.Device, device.DeviceName)
                                 && !_doc.Modules.Any(m => Same(m.Device, device.DeviceName) && Same(m.ModuleName, a.ModuleName)))
                                 .Select(a => $"{a.ModuleName} · {a.SubModuleName}").Distinct())
                        deviceNode.Items.Add(new TreeViewItem { Header = gsd, Tag = device.DeviceName });

                    subnetNode.Items.Add(deviceNode);
                    if (Same(device.DeviceName, select))
                    {
                        deviceNode.IsSelected = true;
                        deviceNode.BringIntoView();
                    }
                }
                ProjectTree.Items.Add(subnetNode);
            }
            if (select == null || !_doc.Devices.Any(d => Same(d.DeviceName, select)))
                ShowDevice(null);
        }

        private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
            ShowDevice((ProjectTree.SelectedItem as TreeViewItem)?.Tag as string);

        // ------------------------------------------------------------------ device

        private void ShowDevice(string? name)
        {
            DeviceSpec? device = name == null ? null : _doc.Devices.FirstOrDefault(d => Same(d.DeviceName, name));
            _device = device?.DeviceName;
            DevicePanel.IsEnabled = device != null;
            UpdateButtons();

            DeviceTitle.Text = device?.DeviceName ?? string.Empty;
            KitDefinition? kit = device?.KitId == null ? null : _catalog?.FindKit(device.KitId);
            KitBox.Text = device == null ? string.Empty
                : device.KitId == null ? "NOT LINKED TO A KIT"
                : kit == null ? $"{device.KitId} (not in catalog v{_catalog?.Version})"
                : $"{kit.Id} — {kit.Name}{(kit.IsModular ? " [modular]" : string.Empty)}";
            TypeBox.Text = device?.TypeKey ?? string.Empty;
            FirmwareBox.Text = device?.Firmware ?? string.Empty;
            GroupBox.Text = device?.Group ?? string.Empty;
            CommentBox.Text = device?.Comment ?? string.Empty;

            InterfacesGrid.ItemsSource = device == null ? null : _doc.Interfaces
                .Where(i => Same(i.Device, device.DeviceName))
                .Select(i => new InterfaceRow(i))
                .ToList();
            ModulesGrid.ItemsSource = device == null ? null : _doc.Modules.Where(m => Same(m.Device, device.DeviceName)).OrderBy(m => m.Slot ?? -1).ToList();
            AddressesGrid.ItemsSource = device == null ? null : _doc.ModuleAddresses.Where(a => Same(a.Device, device.DeviceName)).ToList();
            int tags = device == null ? 0 : _doc.IoTags.Count(t => Same(t.IoDevice, device.DeviceName));
            TagsText.Text = device == null ? string.Empty : $"{tags} I/O tag(s) on this device.";
        }

        private void SaveDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _device == null)
                return;
            InterfacesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var edits = (InterfacesGrid.ItemsSource as IEnumerable<InterfaceRow> ?? Enumerable.Empty<InterfaceRow>())
                .Select(r => new InterfaceEdit { InterfaceItem = r.InterfaceItem, IpAddress = (r.IpAddress ?? string.Empty).Trim(), PnDeviceName = (r.PnDeviceName ?? string.Empty).Trim() })
                .ToList();
            List<string> errors = ProjectEditService.UpdateFreeFields(_dbPath, _device, CommentBox.Text.Trim(), edits);
            if (errors.Count > 0)
            {
                Status(string.Join("  ", errors), error: true);
                return;
            }
            Refresh(_device);
            Status($"'{_device}' saved.");
        }

        private void DiscardDevice_Click(object sender, RoutedEventArgs e) => ShowDevice(_device);

        private void DeleteDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _device == null)
                return;
            string name = _device;
            if (MessageBox.Show(Window.GetWindow(this), $"Delete device '{name}' with its modules, interfaces, I/Q addresses and tags?",
                    "Delete device", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            ProjectEditService.DeleteDevice(_dbPath, name);
            _device = null;
            Refresh();
            Status($"'{name}' deleted.");
        }

        private void AddDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _catalog == null)
                return;
            var window = new AddDeviceWindow(_dbPath, _catalog, _doc) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true)
            {
                Refresh(window.AddedDevice);
                Status($"'{window.AddedDevice}' added from kit '{window.AddedKit}'.");
            }
        }

        // ------------------------------------------------------------------ E3: tags, rename, modules

        private void Tags_Click(object sender, RoutedEventArgs e) => OpenTags(null);

        private void DeviceTags_Click(object sender, RoutedEventArgs e) => OpenTags(_device);

        private void OpenTags(string? device)
        {
            if (_dbPath == null)
                return;
            var window = new TagsWindow(_dbPath, device) { Owner = Window.GetWindow(this) };
            window.ShowDialog();
            if (window.Saved)
            {
                Refresh(_device);
                Status("I/O tags saved.");
            }
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _device == null)
                return;
            var input = new InputWindow("Rename device",
                $"New name for '{_device}'. Modules, I/Q ranges and references follow; the PROFINET name too if it was the default.",
                _device, option: $"Also rename tags whose name contains '{_device}'", optionChecked: true) { Owner = Window.GetWindow(this) };
            if (input.ShowDialog() != true || input.Value == _device)
                return;
            List<string> errors = ProjectEditService.RenameDevice(_dbPath, _device, input.Value, input.OptionChecked);
            if (errors.Count > 0)
            {
                Status(string.Join("  ", errors), error: true);
                return;
            }
            string old = _device;
            Refresh(input.Value);
            Status($"'{old}' renamed to '{input.Value}'.");
        }

        private void AddModule_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _device == null || _catalog == null)
                return;
            DeviceSpec device = _doc.Devices.First(d => Same(d.DeviceName, _device));
            KitDefinition? kit = device.KitId == null ? null : _catalog.FindKit(device.KitId);
            if (kit == null || !kit.IsModular)
            {
                Status($"'{_device}' is not a modular kit: its modules are fixed.", error: true);
                return;
            }
            var window = new AddModuleWindow(_dbPath, _catalog, _doc, _device, kit) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true)
            {
                Refresh(_device);
                Status($"Added to '{_device}': {window.Created}");
            }
        }

        private void RemoveModule_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _device == null || _catalog == null)
                return;
            string? module = (ModulesGrid.SelectedItem as ModuleSpec)?.ModuleName ?? (AddressesGrid.SelectedItem as ModuleAddressSpec)?.ModuleName;
            if (module == null)
            {
                Status("Select the module in the Modules list (or a GSD submodule in the I/Q list).", error: true);
                return;
            }
            int tags = _doc.IoTags.Count(t => Same(t.IoDevice, _device) && Same(t.ModuleName, module));
            string question = tags == 0
                ? $"Remove module '{module}' from '{_device}'?"
                : $"Module '{module}' has {tags} I/O tag(s). Remove the module AND its tags?";
            if (MessageBox.Show(Window.GetWindow(this), question, "Remove module", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            List<string> errors = ProjectEditService.RemoveModule(_dbPath, _catalog, _device, module, deleteTags: tags > 0);
            if (errors.Count > 0)
            {
                Status(string.Join("  ", errors), error: true);
                return;
            }
            Refresh(_device);
            Status($"Module '{module}' removed from '{_device}'" + (tags > 0 ? $" with {tags} tag(s)." : "."));
        }

        // ------------------------------------------------------------------ check / export

        private void Check_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null || _catalog == null)
                return;
            ProjectCheckReport report = ProjectEditService.Check(_dbPath, _catalog);
            var lines = report.Errors.Select(CheckLine.Error).Concat(report.Warnings.Select(CheckLine.Warning)).ToList();
            if (lines.Count == 0)
                lines.Add(new CheckLine("Approved and valid: the project can be generated.", ThemeBrushes.Success));
            ShowCheck(lines, $"Check against catalog v{report.CatalogVersion}: {report.Errors.Count} error(s), {report.Warnings.Count} warning(s)");
        }

        // ------------------------------------------------------------------ helpers

        private void ShowCheck(List<CheckLine> lines, string header)
        {
            CheckHeader.Text = header;
            CheckList.ItemsSource = lines;
        }

        private void UpdateButtons()
        {
            bool ready = _dbPath != null && _catalog != null;
            AddDeviceButton.IsEnabled = ready;
            CheckButton.IsEnabled = ready;
            LinkButton.IsEnabled = ready;
            GenerateButton.IsEnabled = ready && !_shell.IsBusy;
            NewProjectButton.IsEnabled = !_shell.IsBusy;
            TagsButton.IsEnabled = _dbPath != null;
            DeleteDeviceButton.IsEnabled = _dbPath != null && _device != null;
        }

        private void Status(string text, bool error = false)
        {
            StatusText.Text = text;
            ThemeBrushes.Set(StatusText, error ? ThemeBrushes.ErrorKey : ThemeBrushes.NormalKey);
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    public sealed class InterfaceRow
    {
        public InterfaceRow(InterfaceSpec i)
        {
            InterfaceItem = i.InterfaceItem;
            Subnet = i.Subnet;
            IoSystem = i.MasterIoSystem.Length == 0 ? string.Empty : $"{i.MasterIoSystem} ({i.MasterIoSystemNumber})";
            IpAddress = i.IpAddress;
            PnDeviceName = i.PnDeviceName;
        }

        public string InterfaceItem { get; }
        public string Subnet { get; }
        public string IoSystem { get; }
        public string? IpAddress { get; set; }
        public string? PnDeviceName { get; set; }
    }

    public sealed class CheckLine
    {
        public CheckLine(string text, Brush brush)
        {
            Text = text;
            Brush = brush;
        }

        public string Text { get; }
        public Brush Brush { get; }

        public static CheckLine Error(string text) => new("ERROR  " + text, ThemeBrushes.Error);
        public static CheckLine Warning(string text) => new("WARN   " + text, ThemeBrushes.Warning);
    }
}
