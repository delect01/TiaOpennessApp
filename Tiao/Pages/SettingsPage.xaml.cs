using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace Tiao.Pages
{
    public partial class SettingsPage : UserControl, IProjectAware
    {
        private readonly MainWindow _shell;

        public SettingsPage(MainWindow shell)
        {
            InitializeComponent();
            _shell = shell;
            Reload();
        }

        public void OnProjectChanged(string? project) { }

        public void OnBusyChanged(bool busy) { }

        private void Reload()
        {
            TiaoSettings s = _shell.Settings;
            FileText.Text = $"Shared by TIAO and the engine: {TiaoSettings.FilePath}";
            CatalogBox.Text = s.ApprovedCatalogRoot ?? string.Empty;
            KeyBox.Text = s.PrivateKeyPath ?? string.Empty;
            EngineBox.Text = EngineRunner.Locate(s) ?? "(not found: build it with build.bat)";
            AdminCheck mode = TiaoAdmin.Check(s);
            ModeText.Text = "Mode: " + mode.Description;
            ThemeBrushes.Set(ModeText, mode.IsAdmin ? ThemeBrushes.SuccessKey : ThemeBrushes.NormalKey);
        }

        private void Changed()
        {
            _shell.SaveSettings();
            _shell.ApplyMode();
            Reload();
        }

        private void CatalogBox_LostFocus(object sender, RoutedEventArgs e)
        {
            string value = CatalogBox.Text.Trim();
            if (value == (_shell.Settings.ApprovedCatalogRoot ?? string.Empty))
                return;
            _shell.Settings.ApprovedCatalogRoot = value.Length == 0 ? null : value;
            Changed();
        }

        private void BrowseCatalog_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Approved catalog folder (the one with current.txt)" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            _shell.Settings.ApprovedCatalogRoot = dialog.FolderName;
            Changed();
        }

        private void KeyBox_LostFocus(object sender, RoutedEventArgs e)
        {
            string value = KeyBox.Text.Trim();
            if (value == (_shell.Settings.PrivateKeyPath ?? string.Empty))
                return;
            _shell.Settings.PrivateKeyPath = value.Length == 0 ? null : value;
            Changed();
        }

        private void BrowseKey_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Private key (*.json)|*.json", Title = "Private catalog key" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            _shell.Settings.PrivateKeyPath = dialog.FileName;
            Changed();
        }

        private void RemoveKey_Click(object sender, RoutedEventArgs e)
        {
            _shell.Settings.PrivateKeyPath = null;
            Changed();
        }

        private void BrowseEngine_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = $"Engine ({EngineRunner.EngineFileName})|{EngineRunner.EngineFileName}", Title = "TIA engine" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            _shell.Settings.Remember(EngineRunner.EnginePathKey, dialog.FileName);
            Changed();
        }

        private void AutoEngine_Click(object sender, RoutedEventArgs e)
        {
            _shell.Settings.Remember(EngineRunner.EnginePathKey, null);
            Changed();
        }
    }
}
