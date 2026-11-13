using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Database;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace TiaTopologyEditor
{
    public partial class MainWindow : Window
    {
        private readonly EditorSettings _settings = EditorSettings.Load();
        private string? _dbPath;
        private ApprovedCatalog? _catalog;
        private GenerationDocument _doc = new();
        private string? _device;

        public MainWindow()
        {
            InitializeComponent();
            if (string.IsNullOrWhiteSpace(_settings.CatalogRoot))
                _settings.CatalogRoot = @"C:\TIA-Approved";
            LoadCatalog(null);
            if (!string.IsNullOrWhiteSpace(_settings.LastProject) && File.Exists(_settings.LastProject))
                OpenProject(_settings.LastProject!);
        }

        // ------------------------------------------------------------------ catalog

        /// <summary>Loads (and verifies with the built-in key) the catalog version a project uses, or the current one.</summary>
        private bool LoadCatalog(string? version)
        {
            _catalog = null;
            try
            {
                _catalog = ApprovedCatalog.Load(_settings.CatalogRoot!, trustedKey: null, version: version);
                CatalogText.Text = $"{_settings.CatalogRoot}  —  version {_catalog.Version}, {_catalog.Kits.Count} kits (signature OK)";
                ThemeBrushes.Set(CatalogText, ThemeBrushes.SuccessKey);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                CatalogText.Text = $"{_settings.CatalogRoot}  —  NOT USABLE: {ex.Message.Replace(Environment.NewLine, " ")}";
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
            if (dialog.ShowDialog(this) != true)
                return;
            _settings.CatalogRoot = dialog.FolderName;
            _settings.Save();
            LoadCatalog(ProjectCatalogVersion());
        }

        // ------------------------------------------------------------------ project

        private void NewProject_Click(object sender, RoutedEventArgs e)
        {
            if (_catalog == null || !LoadCatalog(null))
            {
                Status("A valid approved catalog is needed to create a project.", error: true);
                return;
            }
            var dialog = new OpenFolderDialog { Title = "Choose an EMPTY folder for the new project" };
            if (dialog.ShowDialog(this) != true)
                return;
            try
            {
                string db = ProjectEditService.CreateEmpty(dialog.FolderName, _catalog!);
                OpenProject(db);
                Status($"New project created with catalog v{_catalog!.Version}. Add the devices from the kits.");
            }
            catch (IOException ex)
            {
                Status(ex.Message, error: true);
            }
        }

        private void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Project database (project.db)|*.db", Title = "Open project.db" };
            if (dialog.ShowDialog(this) == true)
                OpenProject(dialog.FileName);
        }

        private void FromExport_Click(object sender, RoutedEventArgs e)
        {
            if (!LoadCatalog(null))
            {
                Status("A valid approved catalog is needed.", error: true);
                return;
            }
            var source = new OpenFolderDialog { Title = "Export folder of an existing TIA project (Devices.csv, blocks\\ ...)" };
            if (source.ShowDialog(this) != true)
                return;
            var target = new OpenFolderDialog { Title = "Choose an EMPTY folder for the new project" };
            if (target.ShowDialog(this) != true)
                return;

            Cursor = System.Windows.Input.Cursors.Wait;
            ProjectFolderResult created;
            try
            {
                created = ProjectFolderService.CreateFromExport(source.FolderName, target.FolderName, _catalog);
            }
            finally
            {
                Cursor = null;
            }

            var lines = new List<CheckLine>();
            lines.AddRange(created.Errors.Select(CheckLine.Error));
            if (created.KitAssignment != null)
                lines.AddRange(created.KitAssignment.NotMatched.Select(p => CheckLine.Error($"{p.Key}: no kit — {p.Value}")));
            if (created.Approval != null)
                lines.AddRange(created.Approval.Errors.Select(CheckLine.Error));
            lines.AddRange(created.Warnings.Select(CheckLine.Warning));
            ShowCheck(lines, created.Success ? "Created from export" : "Not created");

            if (created.Success)
            {
                OpenProject(created.DatabasePath);
                Status(created.Approval?.IsApproved == true
                    ? $"Project created from the export and approved against catalog v{created.Approval.CatalogVersion}."
                    : "Project created, but it is NOT approved: see the list below (missing kits must be created by the administrator).",
                    error: created.Approval?.IsApproved != true);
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
            _settings.LastProject = dbPath;
            _settings.Save();
            LoadCatalog(ProjectCatalogVersion());
            Refresh();
        }

        private string? ProjectCatalogVersion()
        {
            if (_dbPath == null)
                return null;
            var reader = new DbGenerationReader(_dbPath);
            reader.Read();
            return reader.Info.TryGetValue(ProjectDatabase.InfoKeys.CatalogVersion, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : null;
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
            if (MessageBox.Show(this, $"Delete device '{name}' with its modules, interfaces, I/Q addresses and tags?",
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
            var window = new AddDeviceWindow(_dbPath, _catalog, _doc) { Owner = this };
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
            var window = new TagsWindow(_dbPath, device) { Owner = this };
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
                _device, option: $"Also rename tags whose name contains '{_device}'", optionChecked: true) { Owner = this };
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
            var window = new AddModuleWindow(_dbPath, _catalog, _doc, _device, kit) { Owner = this };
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
            if (MessageBox.Show(this, question, "Remove module", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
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

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_dbPath == null)
                return;
            var dialog = new OpenFolderDialog { Title = "Folder for the CSV files" };
            if (dialog.ShowDialog(this) != true)
                return;
            DbExportResult result = new DatabaseExportService().ExportToCsv(_dbPath, dialog.FolderName, Path.Combine(dialog.FolderName, "Catalog.csv"));
            Status(result.Success
                ? $"Exported {result.FileCounts.Count} CSV file(s) to {dialog.FolderName}."
                : "Export failed: " + string.Join("; ", result.Errors), error: !result.Success);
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
            ExportButton.IsEnabled = _dbPath != null;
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

    /// <summary>Last catalog folder and project, in %AppData%\TiaTopologyEditor\settings.json.</summary>
    public sealed class EditorSettings
    {
        public string? CatalogRoot { get; set; }
        public string? LastProject { get; set; }

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TiaTopologyEditor", "settings.json");

        public static EditorSettings Load()
        {
            try
            {
                return File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(FilePath)) ?? new EditorSettings()
                    : new EditorSettings();
            }
            catch (Exception)
            {
                return new EditorSettings();
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception) { /* convenience only */ }
        }
    }
}
