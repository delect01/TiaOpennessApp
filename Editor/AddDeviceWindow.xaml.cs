using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;

namespace TiaTopologyEditor
{
    /// <summary>Adds a copy of an approved kit: the user fills in only the free fields.</summary>
    public partial class AddDeviceWindow : Window
    {
        private readonly string _dbPath;
        private readonly ApprovedCatalog _catalog;
        private readonly GenerationDocument _doc;
        private readonly ObservableCollection<ModuleRow> _modules = new();
        private KitDefinition? _kit;
        private bool _pnEdited;

        public AddDeviceWindow(string dbPath, ApprovedCatalog catalog, GenerationDocument doc)
        {
            InitializeComponent();
            _dbPath = dbPath;
            _catalog = catalog;
            _doc = doc;
            ModulesGrid.ItemsSource = _modules;
            KitList.ItemsSource = catalog.Kits.Select(k => new KitItem(k)).ToList();
        }

        /// <summary>Names of the allowed modules of the selected kit (for the module combo box).</summary>
        public List<string> AllowedNames { get; private set; } = new();

        public string? AddedDevice { get; private set; }
        public string? AddedKit { get; private set; }

        private void KitList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _kit = (KitList.SelectedItem as KitItem)?.Kit;
            FormPanel.IsEnabled = AddButton.IsEnabled = _kit != null;
            ErrorText.Text = string.Empty;
            _modules.Clear();
            if (_kit == null)
                return;

            KitTitle.Text = $"{_kit.Name}  ({_kit.Id})";
            var detail = new List<string> { $"type {_kit.DeviceTypeKey}, firmware {_kit.Firmware}" };
            detail.AddRange(_kit.Modules.Select(m => $"fixed module {m.ModuleName} slot {m.Slot?.ToString() ?? "-"} {m.TypeKey}"));
            detail.AddRange(_kit.Interfaces.Select(i => $"interface {i.InterfaceItem} → {i.Subnet}, {i.MasterIoSystem}"));
            detail.AddRange(_kit.Addresses.Select(a => $"I/Q {a.ModuleName}/{a.SubModuleName} {a.IoType} {a.LengthBits} bits"));
            if (!string.IsNullOrWhiteSpace(_kit.Description))
                detail.Insert(0, _kit.Description);
            KitDetail.Text = string.Join(Environment.NewLine, detail);
            if (CommentBox.Text.Length == 0)
                CommentBox.Text = _kit.DeviceComment;

            IpLabel.Text = _kit.Interfaces.Count > 0 ? $"IP ({_kit.Interfaces[0].InterfaceItem})" : "IP address";
            MoreInterfacesPanel.Visibility = _kit.Interfaces.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            MoreInterfacesGrid.ItemsSource = _kit.Interfaces.Skip(1).Select(i => new MoreInterfaceRow(i)).ToList();

            AllowedNames = _kit.AllowedModules.Select(o => o.Name).ToList();
            ModulesGrid.Items.Refresh();
            ModulesPanel.Visibility = _kit.IsModular ? Visibility.Visible : Visibility.Collapsed;
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Default PROFINET name = device name in lower case, until the user types one.
            if (!_pnEdited)
            {
                PnBox.Text = NameBox.Text.Trim().ToLowerInvariant();
                _pnEdited = false;
            }
        }

        private void PnBox_TextChanged(object sender, TextChangedEventArgs e) =>
            _pnEdited = PnBox.IsKeyboardFocusWithin;

        private void AddModule_Click(object sender, RoutedEventArgs e)
        {
            if (_kit == null || AllowedNames.Count == 0)
                return;
            // Next slot after the highest used (fixed modules + rows).
            int next = _kit.Modules.Where(m => m.Slot != null).Select(m => m.Slot!.Value)
                .Concat(_modules.Where(m => m.Slot != null).Select(m => m.Slot!.Value))
                .DefaultIfEmpty(0).Max() + 1;
            KitModuleOption first = _kit.AllowedModules[0];
            bool gsd = string.IsNullOrWhiteSpace(first.TypeKey);
            _modules.Add(new ModuleRow
            {
                Option = first.Name,
                ModuleName = gsd ? string.Empty : $"{KitDefinition.DevicePlaceholder}_{next}",
                Slot = gsd ? null : next,
            });
        }

        private void RemoveModule_Click(object sender, RoutedEventArgs e)
        {
            if (ModulesGrid.SelectedItem is ModuleRow row)
                _modules.Remove(row);
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            if (_kit == null)
                return;
            ModulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            MoreInterfacesGrid.CommitEdit(DataGridEditingUnit.Row, true);

            var request = new KitCopyRequest
            {
                KitId = _kit.Id,
                DeviceName = NameBox.Text.Trim(),
                IpAddress = IpBox.Text.Trim(),
                PnDeviceName = string.IsNullOrWhiteSpace(PnBox.Text) ? null : PnBox.Text.Trim(),
                Comment = CommentBox.Text.Trim(),
                Modules = _modules.Select(m => new KitModuleChoice { Option = m.Option ?? string.Empty, ModuleName = m.ModuleName ?? string.Empty, Slot = m.Slot }).ToList(),
                MoreInterfaces = (MoreInterfacesGrid.ItemsSource as IEnumerable<MoreInterfaceRow> ?? Enumerable.Empty<MoreInterfaceRow>())
                    .Select(r => new InterfaceValues
                    {
                        IpAddress = string.IsNullOrWhiteSpace(r.IpAddress) ? null : r.IpAddress.Trim(),
                        PnDeviceName = string.IsNullOrWhiteSpace(r.PnDeviceName) ? null : r.PnDeviceName.Trim(),
                    })
                    .ToList(),
            };

            KitCopyResult result = KitInstanceService.AddCopy(_dbPath, _catalog, request);
            if (!result.Success)
            {
                ErrorText.Text = string.Join(Environment.NewLine, result.Errors);
                return;
            }
            AddedDevice = request.DeviceName;
            AddedKit = _kit.Id;
            DialogResult = true;
        }

        private sealed class KitItem
        {
            public KitItem(KitDefinition kit) => Kit = kit;
            public KitDefinition Kit { get; }
            public string Display => $"{Kit.Name}{(Kit.IsModular ? "  [modular]" : string.Empty)}\n   {Kit.Id} · {Kit.DeviceTypeKey}";
        }
    }

    public sealed class ModuleRow
    {
        public string? Option { get; set; }
        public string? ModuleName { get; set; }
        public int? Slot { get; set; }
    }

    public sealed class MoreInterfaceRow
    {
        public MoreInterfaceRow(KitInterface i)
        {
            InterfaceItem = i.InterfaceItem;
            Subnet = i.Subnet;
        }

        public string InterfaceItem { get; }
        public string Subnet { get; }
        public string? IpAddress { get; set; }
        public string? PnDeviceName { get; set; }
    }
}
