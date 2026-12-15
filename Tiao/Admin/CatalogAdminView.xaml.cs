using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace Tiao.Admin
{
    public partial class CatalogAdminView : UserControl
    {
        private string? _sourcePath;
        private KitDefinition? _kit; // working copy of the selected kit
        private readonly ObservableCollection<AllowedRow> _allowedRows = new();
        private readonly ObservableCollection<KitTag> _tagRows = new();
        private readonly AdminSettings _settings;

        public CatalogAdminView(IShell shell)
        {
            InitializeComponent();
            _settings = new AdminSettings(shell);
            // Default catalog source: Catalog\Catalog.db of the data root.
            if (string.IsNullOrWhiteSpace(_settings.SourcePath) || !File.Exists(_settings.SourcePath))
            {
                string standard = TiaoPaths.CatalogDb("Catalog");
                if (File.Exists(standard))
                    _settings.SourcePath = standard;
            }
            AllowedGrid.ItemsSource = _allowedRows;
            TagsGrid.ItemsSource = _tagRows;
            ShareRootBox.Text = _settings.ShareRoot ?? string.Empty;
            PrivateKeyBox.Text = _settings.PrivateKey ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(_settings.SourcePath) && File.Exists(_settings.SourcePath))
                OpenSource(_settings.SourcePath!);
            SuggestVersion();
        }

        // ------------------------------------------------------------------ catalog source

        private void OpenSource_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Catalog source (*.db)|*.db", Title = "Open catalog source" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                OpenSource(dialog.FileName);
        }

        private void NewSource_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog { Filter = "Catalog source (*.db)|*.db", FileName = "Catalog.db", Title = "New catalog source", InitialDirectory = TiaoPaths.CatalogDir };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            if (File.Exists(dialog.FileName))
            {
                Status($"'{dialog.FileName}' already exists; use Open source.", error: true);
                return;
            }
            using (CatalogDatabase.Open(dialog.FileName, create: true)) { }
            OpenSource(dialog.FileName);
            Status("New catalog source created. Import the types from Catalog.csv next.");
        }

        private void ImportTypes_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Catalog CSV (*.csv)|*.csv", Title = "Import types from Catalog.csv" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true || _sourcePath == null)
                return;
            List<CatalogEntry> types = CatalogService.Load(dialog.FileName);
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
            {
                var (added, updated) = CatalogDatabase.UpsertTypes(db, types);
                Status($"Types imported: {added} added, {updated} updated.");
            }
            Reload();
        }

        private void OpenSource(string path)
        {
            try
            {
                using (CatalogDatabase.Open(path)) { } // creates / upgrades the schema
            }
            catch (Exception ex)
            {
                Status($"Cannot open '{path}': {ex.Message}", error: true);
                return;
            }
            _sourcePath = path;
            _settings.SourcePath = path;
            _settings.Save();
            SourcePathText.Text = path;
            Tabs.IsEnabled = true;
            ImportTypesButton.IsEnabled = true;
            Reload();
        }

        private void Reload(string? selectKitId = null)
        {
            if (_sourcePath == null)
                return;
            using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
            List<CatalogEntry> types = CatalogDatabase.LoadTypes(db);
            List<KitDefinition> kits = CatalogDatabase.LoadKits(db);
            List<BlockPackageDefinition> packages = CatalogDatabase.LoadBlockPackages(db);
            TypesGrid.ItemsSource = types;
            KitList.ItemsSource = kits.Select(k => new KitItem(k)).ToList();
            ReloadPackages(packages);
            ReloadFiles();
            TagTemplatesTab.Load(_sourcePath, (text, error) => Status(text, error));
            Status($"{types.Count} types, {kits.Count} kits, {packages.Count} block packages.");

            string? id = selectKitId ?? _kit?.Id;
            KitItem? again = KitList.Items.Cast<KitItem>().FirstOrDefault(i => string.Equals(i.Kit.Id, id, StringComparison.OrdinalIgnoreCase));
            if (again != null)
                KitList.SelectedItem = again;
            else
                ShowKit(null);
        }

        // ------------------------------------------------------------------ kits

        private void KitList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            ShowKit((KitList.SelectedItem as KitItem)?.Kit);

        private void ShowKit(KitDefinition? kit)
        {
            // Work on a copy so "Discard changes" just reloads.
            _kit = kit == null ? null : JsonSerializer.Deserialize<KitDefinition>(JsonSerializer.Serialize(kit));
            KitPanel.IsEnabled = _kit != null;
            KitIdBox.Text = _kit?.Id ?? string.Empty;
            KitNameBox.Text = _kit?.Name ?? string.Empty;
            KitDescriptionBox.Text = _kit?.Description ?? string.Empty;
            KitTypeBox.Text = _kit?.DeviceTypeKey ?? string.Empty;
            KitFirmwareBox.Text = _kit?.Firmware ?? string.Empty;
            KitCommentBox.Text = _kit?.DeviceComment ?? string.Empty;
            FixedPartBox.Text = _kit == null ? string.Empty : DescribeFixedPart(_kit);
            ShowKitPackages(_kit);

            _allowedRows.Clear();
            foreach (KitModuleOption option in _kit?.AllowedModules ?? new List<KitModuleOption>())
                _allowedRows.Add(new AllowedRow(option));
            AllowedHeader.Text = _kit?.IsModular == true
                ? "Allowed modules (modular kit): optional limits per module"
                : "Allowed modules: none (fixed layout, every copy is identical)";

            _tagRows.Clear();
            foreach (KitTag tag in _kit?.Tags ?? new List<KitTag>())
                _tagRows.Add(tag);
        }

        private static string DescribeFixedPart(KitDefinition kit)
        {
            var lines = new List<string>();
            lines.AddRange(kit.Modules.Select(m => $"module     {m.ModuleName,-26} slot {(m.Slot?.ToString() ?? "-"),-3} {m.TypeKey}"));
            lines.AddRange(kit.Interfaces.Select(i => $"interface  {i.InterfaceItem,-26} subnet {i.Subnet}, IO system '{i.MasterIoSystem}'"));
            lines.AddRange(kit.Addresses.Select(a => $"I/Q range  {a.ModuleName}/{a.SubModuleName} {a.IoType} {a.LengthBits} bits (start = next free)"));
            return lines.Count == 0 ? "(no fixed modules)" : string.Join(Environment.NewLine, lines);
        }

        /// <summary>One checkbox per block package of the catalog; the kit's own packages are ticked (B4.1).</summary>
        private void ShowKitPackages(KitDefinition? kit)
        {
            KitPackagesPanel.Children.Clear();
            if (kit == null || _sourcePath == null)
                return;

            using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
            List<BlockPackageDefinition> packages = CatalogDatabase.LoadBlockPackages(db);
            if (packages.Count == 0)
            {
                KitPackagesPanel.Children.Add(new TextBlock { Text = "No block packages in this catalog yet.", TextWrapping = TextWrapping.Wrap });
                return;
            }
            foreach (BlockPackageDefinition package in packages)
            {
                KitPackagesPanel.Children.Add(new CheckBox
                {
                    Content = $"{package.Id}  v{package.Version}",
                    Tag = package.Id,
                    IsChecked = kit.BlockPackageIds.Contains(package.Id, StringComparer.OrdinalIgnoreCase),
                });
            }
        }

        private void SaveKit_Click(object sender, RoutedEventArgs e)
        {
            if (_kit == null || _sourcePath == null)
                return;
            AllowedGrid.CommitEdit(DataGridEditingUnit.Row, true);
            TagsGrid.CommitEdit(DataGridEditingUnit.Row, true);

            _kit.Name = KitNameBox.Text.Trim();
            _kit.Description = KitDescriptionBox.Text.Trim();
            _kit.Firmware = KitFirmwareBox.Text.Trim();
            _kit.DeviceComment = KitCommentBox.Text.Trim();
            _kit.AllowedModules = _allowedRows.Select(r => r.ToOption()).ToList();
            _kit.Tags = _tagRows.ToList();
            _kit.BlockPackageIds = KitPackagesPanel.Children.OfType<CheckBox>()
                .Where(c => c.IsChecked == true)
                .Select(c => (string)c.Tag)
                .ToList();

            try
            {
                using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
                CatalogDatabase.SaveKit(db, _kit);
            }
            catch (InvalidDataException ex)
            {
                Status(ex.Message.Replace(Environment.NewLine, " "), error: true);
                return;
            }
            Reload(_kit.Id);
            Status($"Kit '{_kit.Id}' saved. Publish a new version to make it available to users.");
        }

        private void DiscardKit_Click(object sender, RoutedEventArgs e) => Reload(_kit?.Id);

        private void DeleteKit_Click(object sender, RoutedEventArgs e)
        {
            if (KitList.SelectedItem is not KitItem item || _sourcePath == null)
                return;
            if (MessageBox.Show(Window.GetWindow(this), $"Delete kit '{item.Kit.Id}' from the catalog source?\n\nProjects that use it will stop " +
                                      "passing the approval check once a version without it is published.",
                    "Delete kit", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                CatalogDatabase.DeleteKit(db, item.Kit.Id);
            _kit = null;
            Reload();
            Status($"Kit '{item.Kit.Id}' deleted from the catalog source.");
        }

        private void NewKit_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var window = new NewKitWindow(_sourcePath, _settings) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true)
            {
                Reload(window.CreatedKitId);
                Status($"Kit '{window.CreatedKitId}' created. Review it, set the limits and save; then publish.");
            }
        }

        // ------------------------------------------------------------------ block packages

        private BlockPackageDefinition? _package; // working copy of the selected package

        private void ReloadPackages(List<BlockPackageDefinition> packages, string? selectId = null)
        {
            string? id = selectId ?? _package?.Id;
            PackageList.ItemsSource = packages.Select(p => new PackageItem(p)).ToList();
            PackageItem? again = PackageList.Items.Cast<PackageItem>()
                .FirstOrDefault(i => string.Equals(i.Package.Id, id, StringComparison.OrdinalIgnoreCase));
            if (again != null)
                PackageList.SelectedItem = again;
            else
                ShowPackage(null);
        }

        private void PackageList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            ShowPackage((PackageList.SelectedItem as PackageItem)?.Package);

        private void ShowPackage(BlockPackageDefinition? package)
        {
            _package = package == null ? null : JsonSerializer.Deserialize<BlockPackageDefinition>(JsonSerializer.Serialize(package));
            PackagePanel.IsEnabled = _package != null;
            PackageIdBox.Text = _package?.Id ?? string.Empty;
            PackageNameBox.Text = _package?.Name ?? string.Empty;
            PackageVersionBox.Text = _package?.Version ?? string.Empty;
            PackageDescriptionBox.Text = _package?.Description ?? string.Empty;
            PackageSourceBox.Text = _package == null ? string.Empty : $"{_package.SourceProgram}  (PLC {_package.SourcePlc})";
            MembersGrid.ItemsSource = _package?.Members.Select(m => new MemberRow(m)).ToList();
            RequirementsBox.Text = _package == null ? string.Empty : DescribeRequirements(_package.Requirements);

            PackageCheckText.Text = string.Empty;
            if (_package != null && _sourcePath != null)
            {
                List<string> problems = BlockPackageService.CheckFiles(CatalogSourceFiles.FolderFor(_sourcePath), _package);
                PackageCheckText.Text = problems.Count == 0 ? "XML files OK" : string.Join("; ", problems);
                ThemeBrushes.Set(PackageCheckText, problems.Count == 0 ? ThemeBrushes.SuccessKey : ThemeBrushes.ErrorKey);
            }
        }

        private static string DescribeRequirements(BlockPackageRequirements r)
        {
            var lines = new List<string>();
            if (r.GlobalDbs.Count > 0)
                lines.Add($"Global DBs: {string.Join(", ", r.GlobalDbs)}");
            if (r.InstanceDbs.Count > 0)
                lines.Add($"Instance DBs (created by each project): {string.Join(", ", r.InstanceDbs.Select(d => $"{d.Name} ({d.Of})"))}");
            foreach (IGrouping<string, BlockPackageTag> table in r.Tags.GroupBy(t => t.Table))
                lines.Add($"Tags of '{table.Key}': {string.Join(", ", table.Select(t => t.Name))}");
            if (r.Constants.Count > 0)
                lines.Add($"Constants: {string.Join(", ", r.Constants.Select(t => t.Name))}");
            if (r.SystemConstants.Count > 0)
                lines.Add($"Hardware identifiers: {string.Join(", ", r.SystemConstants)}");
            if (r.SystemInstanceDbs.Count > 0)
                lines.Add($"System instruction DBs (created by TIA): {string.Join(", ", r.SystemInstanceDbs.Select(d => $"{d.Name} ({d.Of})"))}");
            return lines.Count == 0 ? "None." : string.Join(Environment.NewLine, lines);
        }

        private void NewPackage_Click(object sender, RoutedEventArgs e) => OpenPackageWindow(null);

        private void NewPackageVersion_Click(object sender, RoutedEventArgs e)
        {
            if (PackageList.SelectedItem is PackageItem item)
                OpenPackageWindow(item.Package);
            else
                Status("Select the package to make a new version of.", error: true);
        }

        private void OpenPackageWindow(BlockPackageDefinition? existing)
        {
            if (_sourcePath == null)
                return;
            var window = new NewBlockPackageWindow(_sourcePath, existing) { Owner = Window.GetWindow(this) };
            if (window.ShowDialog() == true)
            {
                using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                    ReloadPackages(CatalogDatabase.LoadBlockPackages(db), window.SavedPackageId);
                ReloadFiles();
                Status($"Block package '{window.SavedPackageId}' saved. Publish a new version to make it available to users.");
            }
        }

        private void SavePackage_Click(object sender, RoutedEventArgs e)
        {
            if (_package == null || _sourcePath == null)
                return;
            _package.Name = PackageNameBox.Text.Trim();
            _package.Description = PackageDescriptionBox.Text.Trim();
            if (_package.Name.Length == 0)
            {
                Status("The package needs a name.", error: true);
                return;
            }
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
            {
                CatalogDatabase.SaveBlockPackage(db, _package);
                ReloadPackages(CatalogDatabase.LoadBlockPackages(db), _package.Id);
            }
            Status($"Block package '{PackageIdBox.Text}' saved.");
        }

        private void DiscardPackage_Click(object sender, RoutedEventArgs e) =>
            ShowPackage((PackageList.SelectedItem as PackageItem)?.Package);

        private void DeletePackage_Click(object sender, RoutedEventArgs e)
        {
            if (PackageList.SelectedItem is not PackageItem item || _sourcePath == null)
                return;
            if (MessageBox.Show(Window.GetWindow(this), $"Delete block package '{item.Package.Id}' and its XML files from the catalog source?",
                    "Delete block package", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            BlockPackageService.Delete(_sourcePath, item.Package.Id);
            _package = null;
            Reload();
            Status($"Block package '{item.Package.Id}' deleted from the catalog source.");
        }

        private sealed class PackageItem
        {
            public PackageItem(BlockPackageDefinition package) => Package = package;
            public BlockPackageDefinition Package { get; }
            public string Display => $"{Package.Id}  v{Package.Version}  —  {Package.Members.Count} blocks";
            public override string ToString() => Display;
        }

        private sealed class MemberRow
        {
            public MemberRow(BlockPackageMember m)
            {
                Role = m.Role;
                Type = m.Kind == "Type" ? "UDT" : m.BlockType;
                Name = m.Name;
                Number = m.Number?.ToString() ?? string.Empty;
                Language = m.ProgrammingLanguage;
                GroupPath = m.GroupPath;
            }

            public string Role { get; }
            public string Type { get; }
            public string Name { get; }
            public string Number { get; }
            public string Language { get; }
            public string GroupPath { get; }
        }

        // ------------------------------------------------------------------ types

        private void TypesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TypesGrid.SelectedItem is not CatalogEntry t)
                return;
            TypeKeyBox.Text = t.TypeKey;
            TypeRoleBox.SelectedIndex = t.Role == CatalogItemRole.Root ? 0 : 1;
            TypeMlfbBox.Text = t.Mlfb;
            TypeTiaBox.Text = t.TiaVersion;
            TypeIdentifierBox.Text = t.Identifier;
            TypeDescriptionBox.Text = t.Description;
        }

        private void NewType_Click(object sender, RoutedEventArgs e)
        {
            TypesGrid.SelectedItem = null;
            TypeKeyBox.Text = TypeMlfbBox.Text = TypeIdentifierBox.Text = TypeDescriptionBox.Text = string.Empty;
            TypeTiaBox.Text = "21";
            TypeRoleBox.SelectedIndex = 1;
            TypeKeyBox.Focus();
        }

        private void SaveType_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var type = new CatalogEntry
            {
                TypeKey = TypeKeyBox.Text.Trim(),
                Role = TypeRoleBox.SelectedIndex == 0 ? CatalogItemRole.Root : CatalogItemRole.Module,
                Mlfb = TypeMlfbBox.Text.Trim(),
                TiaVersion = TypeTiaBox.Text.Trim(),
                Identifier = TypeIdentifierBox.Text.Trim(),
                Description = TypeDescriptionBox.Text.Trim(),
            };
            try
            {
                using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
                CatalogDatabase.SaveType(db, type);
            }
            catch (InvalidDataException ex)
            {
                Status(ex.Message, error: true);
                return;
            }
            Reload();
            Status($"Type '{type.TypeKey}' saved.");
        }

        private void DeleteType_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null || TypesGrid.SelectedItem is not CatalogEntry t)
                return;
            if (MessageBox.Show(Window.GetWindow(this), $"Delete type '{t.TypeKey}'?\n\nProjects that use it will stop passing the approval " +
                                      "check once a version without it is published.",
                    "Delete type", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            try
            {
                using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
                CatalogDatabase.DeleteType(db, t.TypeKey);
            }
            catch (InvalidDataException ex)
            {
                Status(ex.Message, error: true);
                return;
            }
            Reload();
            Status($"Type '{t.TypeKey}' deleted.");
        }

        // ------------------------------------------------------------------ approved files

        private void ReloadFiles()
        {
            if (_sourcePath == null)
                return;
            List<CatalogSourceFile> files = CatalogSourceFiles.List(_sourcePath);
            FilesGrid.ItemsSource = files.Select(f => new FileRow(f)).ToList();
            string folder = CatalogSourceFiles.FolderFor(_sourcePath);
            FilesFolderText.Text = $"Approved files in {folder} (TIA template projects, block library, other documents). " +
                                   "They are copied and signed into every published version.";
            PublishFilesText.Text = $"{files.Count} file(s), {files.Sum(f => f.Size) / 1048576.0:0.0} MB (from the Files tab)";

            string gsd = GsdAmlLibrary.SourcePath(_sourcePath);
            try
            {
                List<GsdAmlDevice> devices = File.Exists(gsd) ? GsdAmlLibrary.Read(gsd) : new List<GsdAmlDevice>();
                GsdAmlText.Text = devices.Count == 0
                    ? "GSD devices AML: none. Projects without their own golden AML cannot create GSD devices."
                    : $"GSD devices AML ({GsdAmlLibrary.RelativePath}): {devices.Count} device(s) of " +
                      $"{devices.Select(d => d.Identifier).Distinct(StringComparer.OrdinalIgnoreCase).Count()} GSD type(s): " +
                      string.Join(", ", devices.Select(d => d.SourceName));
            }
            catch (Exception ex) when (ex is IOException || ex is System.Xml.XmlException)
            {
                GsdAmlText.Text = $"GSD devices AML not readable: {ex.Message}";
            }
        }

        private void SetGsdAml_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var dialog = new OpenFileDialog
            {
                Title = "CAx export of a project with the GSD devices (e.g. <Project>\\Hardware\\<Project>.aml)",
                Filter = "CAx export (*.aml)|*.aml",
            };
            if (Directory.Exists(TiaoPaths.Root))
                dialog.InitialDirectory = TiaoPaths.Root;
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            try
            {
                Cursor = System.Windows.Input.Cursors.Wait;
                List<GsdAmlDevice> devices = GsdAmlLibrary.Build(dialog.FileName, GsdAmlLibrary.SourcePath(_sourcePath));
                Status($"GSD devices AML updated: {devices.Count} device(s) of " +
                       $"{devices.Select(d => d.Identifier).Distinct(StringComparer.OrdinalIgnoreCase).Count()} GSD type(s). " +
                       "Publish a new version to distribute it.");
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Xml.XmlException || ex is UnauthorizedAccessException)
            {
                Status($"GSD devices AML not changed: {ex.Message}", error: true);
            }
            finally
            {
                Cursor = null;
            }
            ReloadFiles();
        }

        private string FileCategory => (FileCategoryBox.SelectedItem as ComboBoxItem)?.Content as string ?? "other";

        private void AddFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var dialog = new OpenFileDialog { Multiselect = true, Title = $"Add approved files to '{FileCategory}'" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            try
            {
                List<string> added = CatalogSourceFiles.AddFiles(_sourcePath, FileCategory, dialog.FileNames);
                Status($"{added.Count} file(s) added to '{FileCategory}'. Publish a new version to distribute them.");
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                Status(ex.Message, error: true);
            }
            ReloadFiles();
        }

        private void AddFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var dialog = new OpenFolderDialog { Title = $"Add a folder to '{FileCategory}' (e.g. a TIA template project)" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            try
            {
                int count = CatalogSourceFiles.AddFolder(_sourcePath, FileCategory, dialog.FolderName);
                Status($"Folder '{Path.GetFileName(dialog.FolderName)}' added to '{FileCategory}' ({count} files). Publish a new version to distribute it.");
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                Status(ex.Message, error: true);
            }
            ReloadFiles();
        }

        private void RemoveFile_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            List<FileRow> rows = FilesGrid.SelectedItems.Cast<FileRow>().ToList();
            if (rows.Count == 0)
                return;
            if (MessageBox.Show(Window.GetWindow(this), $"Remove {rows.Count} file(s) from the approved files?", "Remove",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            foreach (FileRow row in rows)
                CatalogSourceFiles.Remove(_sourcePath, row.Path);
            ReloadFiles();
            Status($"{rows.Count} file(s) removed. Publish a new version to apply it.");
        }

        private void OpenFilesFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            string folder = CatalogSourceFiles.FolderFor(_sourcePath);
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start("explorer.exe", folder);
        }

        // ------------------------------------------------------------------ publish

        private void BrowseShare_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Approved catalog folder (network share)" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                ShareRootBox.Text = dialog.FolderName;
                SuggestVersion();
            }
        }

        private void BrowseKey_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Private key (*.json)|*.json", Title = "Private catalog key" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                PrivateKeyBox.Text = dialog.FileName;
        }

        private void Publish_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            string share = ShareRootBox.Text.Trim();
            string version = VersionBox.Text.Trim();
            string keyPath = PrivateKeyBox.Text.Trim();
            if (share.Length == 0 || version.Length == 0 || keyPath.Length == 0)
            {
                Log("Fill in the catalog folder, the new version and the private key.");
                return;
            }

            _settings.ShareRoot = share;
            _settings.PrivateKey = keyPath;
            _settings.Save();

            if (MessageBox.Show(Window.GetWindow(this), $"Publish catalog version {version} to\n{share}\n\nIt becomes the current version for every user.",
                    "Publish", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;

            try
            {
                CatalogKey key = CatalogKey.Load(keyPath);
                // Approved files (Files tab) are taken from <source>.files automatically.
                string package = ApprovedCatalog.PublishFromSource(_sourcePath, version, share, key, Environment.UserName);
                CatalogVerification check = ApprovedCatalog.Verify(package, key.PublicOnly());
                Log($"Published {package}");
                Log($"  key {key.KeyId}, {check.Manifest?.Files.Count ?? 0} file(s), verification {(check.IsValid ? "OK" : "FAILED: " + string.Join("; ", check.Errors))}");
                if (CatalogKey.Embedded is { } embedded && embedded.KeyId != key.KeyId)
                    Log($"  WARNING: this key ({key.KeyId}) is not the one built into the apps ({embedded.KeyId}); users' apps will reject this catalog.");
                SuggestVersion();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException ||
                                       ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                Log($"ERROR: {ex.Message}");
            }
        }

        private void Verify_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string package = ApprovedCatalog.ResolvePackageDir(ShareRootBox.Text.Trim());
                CatalogVerification check = ApprovedCatalog.Verify(package); // key built into the apps
                Log($"Verify {package} with the key built into the apps:");
                foreach (string error in check.Errors)
                    Log($"  ERROR: {error}");
                if (check.IsValid)
                {
                    ApprovedCatalog catalog = ApprovedCatalog.Load(package);
                    Log($"  VALID - version {catalog.Version}, {catalog.Types.Count} types, {catalog.Kits.Count} kits, " +
                        $"{catalog.BlockPackages.Count} block packages " +
                        $"(published {check.Manifest!.PublishedUtc} by {check.Manifest.Publisher})");
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                Log($"ERROR: {ex.Message}");
            }
        }

        /// <summary>Next version = current "catalog-vN" + 1 when N is a number.</summary>
        private void SuggestVersion()
        {
            try
            {
                string current = Path.Combine(ShareRootBox.Text.Trim(), ApprovedCatalog.CurrentFileName);
                if (File.Exists(current) && int.TryParse(File.ReadAllText(current).Trim().Replace(ApprovedCatalog.PackagePrefix, string.Empty), out int n))
                    VersionBox.Text = (n + 1).ToString();
            }
            catch (Exception) { /* leave the box as it is */ }
        }

        // ------------------------------------------------------------------ helpers

        private void Status(string text, bool error = false)
        {
            StatusText.Text = text;
            ThemeBrushes.Set(StatusText, error ? ThemeBrushes.ErrorKey : ThemeBrushes.NormalKey);
        }

        private void Log(string line)
        {
            PublishLog.AppendText(line + Environment.NewLine);
            PublishLog.ScrollToEnd();
        }

        private sealed class KitItem
        {
            public KitItem(KitDefinition kit) => Kit = kit;
            public KitDefinition Kit { get; }
            public string Display => $"{Kit.Id}  —  {Kit.Name}{(Kit.IsModular ? "  [modular]" : string.Empty)}";
        }
    }

    public sealed class FileRow
    {
        public FileRow(CatalogSourceFile file)
        {
            Path = file.Path;
            Category = file.Category;
            SizeKb = Math.Max(1, (file.Size + 1023) / 1024);
            Modified = file.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }

        public string Path { get; }
        public string Category { get; }
        public long SizeKb { get; }
        public string Modified { get; }
    }

    /// <summary>Editable row for an allowed module (limits only; type and ranges stay as derived).</summary>
    public sealed class AllowedRow
    {
        private readonly KitModuleOption _option;

        public AllowedRow(KitModuleOption option)
        {
            _option = option;
            MinSlot = option.MinSlot;
            MaxSlot = option.MaxSlot;
            MaxCount = option.MaxCount;
        }

        public string Name => _option.Name;
        public string TypeKey => string.IsNullOrEmpty(_option.TypeKey) ? "(GSD submodule)" : _option.TypeKey;
        public string Ranges => string.Join(", ", _option.Addresses.Select(a => a.IoType + a.LengthBits));
        public int? MinSlot { get; set; }
        public int? MaxSlot { get; set; }
        public int? MaxCount { get; set; }

        public KitModuleOption ToOption()
        {
            _option.MinSlot = MinSlot;
            _option.MaxSlot = MaxSlot;
            _option.MaxCount = MaxCount;
            return _option;
        }
    }
}
