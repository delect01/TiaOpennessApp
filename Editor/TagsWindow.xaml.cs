using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace TiaTopologyEditor
{
    /// <summary>
    /// All I/O tags of the project in one grid: filter, edit, paste from Excel, shift addresses,
    /// validate (addresses must lie in approved module ranges) and save.
    /// </summary>
    public partial class TagsWindow : Window
    {
        private const string All = "(all)";
        private readonly string _dbPath;
        private GenerationDocument _doc;
        private readonly ObservableCollection<TagRow> _rows;
        private readonly ICollectionView _view;
        private bool _dirty;

        public TagsWindow(string dbPath, string? device = null)
        {
            InitializeComponent();
            _dbPath = dbPath;
            _doc = new DbGenerationReader(dbPath).Read().Document;
            _rows = new ObservableCollection<TagRow>(TagService.Load(_doc));
            _view = CollectionViewSource.GetDefaultView(_rows);
            _view.Filter = Matches;
            TagsGrid.ItemsSource = _view;

            FillFilters();
            if (device != null)
                DeviceFilter.SelectedItem = DeviceFilter.Items.Cast<string>().FirstOrDefault(d => d == device) ?? All;
            UpdateCount();
            Closing += OnClosing;
        }

        public bool Saved { get; private set; }

        // ------------------------------------------------------------------ filters

        private void FillFilters()
        {
            PlcFilter.ItemsSource = new[] { All }.Concat(TagService.PlcCandidates(_doc)).ToList();
            DeviceFilter.ItemsSource = new[] { All }.Concat(_doc.Devices.Select(d => d.DeviceName).OrderBy(n => n)).ToList();
            TableFilter.ItemsSource = new[] { All }.Concat(_rows.Select(r => r.TagTable).Where(t => t.Length > 0).Distinct().OrderBy(t => t)).ToList();
            PlcFilter.SelectedIndex = DeviceFilter.SelectedIndex = TableFilter.SelectedIndex = 0;
        }

        private bool Matches(object item)
        {
            var row = (TagRow)item;
            string plc = PlcFilter.SelectedItem as string ?? All;
            string device = DeviceFilter.SelectedItem as string ?? All;
            string table = TableFilter.SelectedItem as string ?? All;
            string search = SearchBox.Text.Trim();
            return (plc == All || Same(row.Plc, plc))
                   && (device == All || Same(row.IoDevice, device))
                   && (table == All || Same(row.TagTable, table))
                   && (search.Length == 0
                       || row.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                       || row.Address.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                       || (row.Comment ?? string.Empty).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_view == null)
                return;
            _view.Refresh();
            UpdateCount();
        }

        private void Search_Changed(object sender, TextChangedEventArgs e) => Filter_Changed(sender, null!);

        private void UpdateCount() =>
            CountText.Text = $"{_view.Cast<object>().Count()} of {_rows.Count} tag(s){(_dirty ? "  —  unsaved changes" : string.Empty)}";

        // ------------------------------------------------------------------ editing

        private string DefaultPlc() =>
            PlcFilter.SelectedItem is string p && p != All ? p : TagService.PlcCandidates(_doc).FirstOrDefault() ?? string.Empty;

        private string DefaultTable() =>
            TableFilter.SelectedItem is string t && t != All ? t : DeviceFilter.SelectedItem is string d && d != All ? d : "NEW_TAGS";

        private void AddTag_Click(object sender, RoutedEventArgs e)
        {
            var row = new TagRow { Plc = DefaultPlc(), TagTable = DefaultTable(), Name = "NEW_TAG", Type = "Bool" };
            _rows.Add(row);
            MarkDirty();
            Select(row, edit: true);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            List<TagRow> selected = TagsGrid.SelectedItems.Cast<TagRow>().ToList();
            if (selected.Count == 0)
                return;
            if (MessageBox.Show(this, $"Delete {selected.Count} tag(s)?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            foreach (TagRow row in selected)
                _rows.Remove(row);
            MarkDirty();
        }

        private void Paste_Click(object sender, RoutedEventArgs e)
        {
            string text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            List<TagRow> pasted = TagService.ParsePaste(text, DefaultPlc(), DefaultTable());
            if (pasted.Count == 0)
            {
                MessageBox.Show(this, "The clipboard has no rows. Copy cells from Excel with the columns:\n" +
                                      "Name | Type | Address | Comment | Tag table (the last two are optional).", Title);
                return;
            }
            foreach (TagRow row in pasted)
                _rows.Add(row);
            MarkDirty();
            Validate();
            Select(pasted[0], edit: false);
        }

        private void Shift_Click(object sender, RoutedEventArgs e)
        {
            List<TagRow> selected = TagsGrid.SelectedItems.Cast<TagRow>().ToList();
            if (selected.Count == 0 || !int.TryParse(ShiftBox.Text.Trim(), out int bytes) || bytes == 0)
            {
                MessageBox.Show(this, "Select the tags and type a number of bytes (negative to move down).", Title);
                return;
            }
            List<string> notShifted = TagService.Shift(selected, bytes);
            MarkDirty();
            _view.Refresh();
            Validate();
            if (notShifted.Count > 0)
                MessageBox.Show(this, $"Not shifted (invalid address or below 0): {string.Join(", ", notShifted.Take(20))}", Title);
        }

        private void TagsGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction == DataGridEditAction.Commit)
                MarkDirty();
        }

        private void MarkDirty()
        {
            _dirty = true;
            UpdateCount();
        }

        // ------------------------------------------------------------------ validate / save

        private void Validate_Click(object sender, RoutedEventArgs e) => Validate();

        private List<TagIssue> Validate()
        {
            TagsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            List<TagIssue> issues = TagService.Validate(_doc, _rows);
            ShowIssues(issues);
            _view.Refresh();
            return issues;
        }

        private void Save_Click(object sender, RoutedEventArgs e) => Save();

        private bool Save()
        {
            TagsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            List<TagIssue> issues = TagService.SaveAll(_dbPath, _rows);
            ShowIssues(issues);
            if (issues.Any(i => !i.IsWarning))
            {
                IssuesHeader.Text = $"NOT SAVED: {issues.Count(i => !i.IsWarning)} error(s) — fix them (double-click to go to the tag)";
                ThemeBrushes.Set(IssuesHeader, ThemeBrushes.ErrorKey);
                return false;
            }
            _doc = new DbGenerationReader(_dbPath).Read().Document;
            _dirty = false;
            Saved = true;
            _view.Refresh();
            UpdateCount();
            IssuesHeader.Text = $"Saved {_rows.Count} tag(s)" + (issues.Count > 0 ? $" with {issues.Count} warning(s)." : ".");
            ThemeBrushes.Set(IssuesHeader, ThemeBrushes.SuccessKey);
            return true;
        }

        private void ShowIssues(List<TagIssue> issues)
        {
            IssuesList.ItemsSource = issues
                .OrderBy(i => i.IsWarning)
                .Select(i => new IssueLine(i, i.IsWarning ? ThemeBrushes.Warning : ThemeBrushes.Error))
                .ToList();
            IssuesHeader.Text = issues.Count == 0
                ? "No issues."
                : $"{issues.Count(i => !i.IsWarning)} error(s), {issues.Count(i => i.IsWarning)} warning(s) — double-click to go to the tag";
            ThemeBrushes.Set(IssuesHeader, issues.Any(i => !i.IsWarning) ? ThemeBrushes.ErrorKey : ThemeBrushes.NormalKey);
        }

        private void Issues_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (IssuesList.SelectedItem is not IssueLine line || line.Issue.Row >= _rows.Count)
                return;
            TagRow row = _rows[line.Issue.Row];
            if (!_view.Filter(row))
            {
                PlcFilter.SelectedIndex = DeviceFilter.SelectedIndex = TableFilter.SelectedIndex = 0;
                SearchBox.Text = string.Empty;
            }
            Select(row, edit: false);
        }

        private void Select(TagRow row, bool edit)
        {
            TagsGrid.SelectedItem = row;
            TagsGrid.ScrollIntoView(row);
            if (edit)
            {
                TagsGrid.CurrentCell = new DataGridCellInfo(row, TagsGrid.Columns[2]);
                TagsGrid.BeginEdit();
            }
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (!_dirty)
                return;
            MessageBoxResult answer = MessageBox.Show(this, "Save the changes to the I/O tags?", Title,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save()))
                e.Cancel = true;
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private sealed class IssueLine
        {
            public IssueLine(TagIssue issue, Brush brush)
            {
                Issue = issue;
                Brush = brush;
            }

            public TagIssue Issue { get; }
            public Brush Brush { get; }
            public string Text => Issue.ToString();
        }
    }
}
