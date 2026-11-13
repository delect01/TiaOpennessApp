using System.Windows;
using System.Windows.Controls;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;

namespace TiaTopologyEditor
{
    /// <summary>Adds an allowed module to an existing copy of a modular kit.</summary>
    public partial class AddModuleWindow : Window
    {
        private readonly string _dbPath;
        private readonly ApprovedCatalog _catalog;
        private readonly string _device;
        private readonly KitDefinition _kit;
        private readonly int _nextSlot;

        public AddModuleWindow(string dbPath, ApprovedCatalog catalog, GenerationDocument doc, string device, KitDefinition kit)
        {
            InitializeComponent();
            _dbPath = dbPath;
            _catalog = catalog;
            _device = device;
            _kit = kit;
            _nextSlot = doc.Modules.Where(m => m.Device == device && m.Slot != null).Select(m => m.Slot!.Value).DefaultIfEmpty(0).Max() + 1;
            HeaderText.Text = $"Add a module to '{device}' (kit {kit.Id}). Its I/Q addresses are assigned automatically.";
            OptionBox.ItemsSource = kit.AllowedModules.Select(o => o.Name).ToList();
            OptionBox.SelectedIndex = 0;
        }

        public string? Created { get; private set; }

        private KitModuleOption? Option => _kit.AllowedModules.FirstOrDefault(o => o.Name == OptionBox.SelectedItem as string);

        private void OptionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool gsd = string.IsNullOrWhiteSpace(Option?.TypeKey);
            SlotBox.IsEnabled = !gsd;
            SlotBox.Text = gsd ? string.Empty : _nextSlot.ToString();
            NameBox.Text = gsd ? string.Empty : $"{_device}_{_nextSlot}";
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            int? slot = int.TryParse(SlotBox.Text.Trim(), out int s) ? s : null;
            KitCopyResult result = KitInstanceService.AddModule(_dbPath, _catalog, _device,
                new KitModuleChoice { Option = OptionBox.SelectedItem as string ?? string.Empty, ModuleName = NameBox.Text.Trim(), Slot = slot });
            if (!result.Success)
            {
                ErrorText.Text = string.Join(Environment.NewLine, result.Errors);
                return;
            }
            Created = string.Join(", ", result.Created);
            DialogResult = true;
        }
    }
}
