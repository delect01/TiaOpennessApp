using System.Windows;

namespace TiaTopologyEditor
{
    /// <summary>Asks for one value (and optionally a yes/no option).</summary>
    public partial class InputWindow : Window
    {
        public InputWindow(string title, string prompt, string value, string? option = null, bool optionChecked = false)
        {
            InitializeComponent();
            Title = title;
            PromptText.Text = prompt;
            ValueBox.Text = value;
            if (option != null)
            {
                OptionCheck.Content = option;
                OptionCheck.IsChecked = optionChecked;
                OptionCheck.Visibility = Visibility.Visible;
            }
            Loaded += (_, _) => { ValueBox.Focus(); ValueBox.SelectAll(); };
        }

        public string Value => ValueBox.Text.Trim();
        public bool OptionChecked => OptionCheck.IsChecked == true;

        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
