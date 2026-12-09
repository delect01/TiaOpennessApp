using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TiaOpennessApp.Services;

namespace Tiao.Pages
{
    /// <summary>Pages that follow the selected project and the engine state.</summary>
    public interface IProjectAware
    {
        void OnProjectChanged(string? project);

        void OnBusyChanged(bool busy);
    }

    /// <summary>Small helpers shared by the pages.</summary>
    public static class PageSupport
    {
        public const string TiaProjectFilter = "TIA Portal V21 project (*.ap21)|*.ap21|All files (*.*)|*.*";

        /// <summary>Fills a text box with its remembered value and saves it again when it changes.</summary>
        public static void Remember(IShell shell, TextBox box, string key, string? fallback = null)
        {
            box.Text = shell.Settings.GetRemembered(key) ?? fallback ?? string.Empty;
            box.LostFocus += (_, _) =>
            {
                shell.Settings.Remember(key, box.Text.Trim());
                shell.SaveSettings();
            };
        }

        public static void Remember(IShell shell, CheckBox box, string key, bool fallback)
        {
            string? value = shell.Settings.GetRemembered(key);
            box.IsChecked = value == null ? fallback : value == "1";
            box.Checked += (_, _) => Save();
            box.Unchecked += (_, _) => Save();
            void Save()
            {
                shell.Settings.Remember(key, box.IsChecked == true ? "1" : "0");
                shell.SaveSettings();
            }
        }

        /// <summary>Picks a file into <paramref name="box"/>.</summary>
        public static bool BrowseFile(TextBox box, string filter, string? title = null)
        {
            var dialog = new OpenFileDialog { Filter = filter, Title = title ?? "Select a file" };
            string current = box.Text.Trim();
            if (current.Length > 0 && Directory.Exists(Path.GetDirectoryName(current)))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(current);
                dialog.FileName = Path.GetFileName(current);
            }
            if (dialog.ShowDialog(Window.GetWindow(box)) != true)
                return false;
            box.Text = dialog.FileName;
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent)); // remember it
            return true;
        }

        /// <summary>Picks a folder into <paramref name="box"/>.</summary>
        public static bool BrowseFolder(TextBox box, string? title = null)
        {
            var dialog = new OpenFolderDialog { Title = title ?? "Select a folder" };
            string current = box.Text.Trim();
            if (current.Length > 0 && Directory.Exists(current))
                dialog.InitialDirectory = current;
            if (dialog.ShowDialog(Window.GetWindow(box)) != true)
                return false;
            box.Text = dialog.FolderName;
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            return true;
        }

        /// <summary>Project name for a TIA project file, or empty if the path is not usable yet.</summary>
        public static string ProjectNameFor(string tiaProjectPath)
        {
            try
            {
                return tiaProjectPath.Trim().Length == 0 ? string.Empty : TiaoPaths.ProjectNameFrom(tiaProjectPath);
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        /// <summary>Shows a message for a missing value and returns false.</summary>
        public static bool Require(DependencyObject owner, string value, string what)
        {
            if (value.Trim().Length > 0)
                return true;
            MessageBox.Show(Window.GetWindow(owner), $"Enter {what}.", App.Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        /// <summary>Opens a folder in Explorer (creating nothing).</summary>
        public static void OpenFolder(string path)
        {
            if (Directory.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            else
                MessageBox.Show($"The folder does not exist yet:\n{path}", App.Title);
        }
    }
}
