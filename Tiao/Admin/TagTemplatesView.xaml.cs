using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Generation; // CatalogEntry
using TiaOpennessApp.Services;

namespace Tiao.Admin
{
    /// <summary>
    /// Catalog admin, "Tag templates" tab: the I/O tag templates of each module type (catalog table
    /// tag_templates) and the PLC data types they use (plc_types). Same rules as the CLI
    /// --catalog-set-tag-templates / --catalog-delete-tag-templates.
    /// </summary>
    public partial class TagTemplatesView : UserControl
    {
        private string? _sourcePath;
        private Action<string, bool> _status = (_, _) => { };
        private List<CatalogEntry> _types = new();
        private List<TagTemplate> _templates = new();
        private List<PlcTypeDefinition> _plcTypes = new();
        private readonly HashSet<string> _addedTypes = new(StringComparer.OrdinalIgnoreCase); // added, not saved yet
        private readonly ObservableCollection<TemplateRow> _rows = new();
        private string? _currentType;
        private bool _loading;

        public TagTemplatesView()
        {
            InitializeComponent();
            TemplateGrid.ItemsSource = _rows;
            _rows.CollectionChanged += (_, _) => UpdatePreview();
        }

        /// <summary>Reads the templates of the catalog source (called when the source is opened or reloaded).</summary>
        public void Load(string sourcePath, Action<string, bool> status)
        {
            _sourcePath = sourcePath;
            _status = status;
            Reload(_currentType);
        }

        private void Reload(string? select)
        {
            if (_sourcePath == null)
                return;
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
            {
                _types = CatalogDatabase.LoadTypes(db);
                _templates = CatalogDatabase.LoadTagTemplates(db);
                _plcTypes = CatalogDatabase.LoadPlcTypes(db);
            }
            _addedTypes.RemoveWhere(k => _templates.Any(t => Same(t.TypeKey, k)));

            var keys = _templates.Select(t => t.TypeKey).Concat(_addedTypes)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
            TypeList.ItemsSource = keys.Select(k => new TypeItem(k, _templates.Count(t => Same(t.TypeKey, k)))).ToList();
            AddTypeBox.ItemsSource = _types.Select(t => t.TypeKey)
                .Where(k => !keys.Contains(k, StringComparer.OrdinalIgnoreCase))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

            PlcTypesGrid.ItemsSource = _plcTypes.Select(p => new PlcTypeRow(p.Name, p.GroupPath.Length == 0 ? "(root)" : p.GroupPath, UsedBy(p.Name))).ToList();

            TypeItem? again = TypeList.Items.Cast<TypeItem>().FirstOrDefault(i => Same(i.TypeKey, select));
            if (again != null)
                TypeList.SelectedItem = again;
            else
                ShowType(null);
        }

        /// <summary>Module types whose templates use the PLC type, directly or through another PLC type.</summary>
        private string UsedBy(string plcType)
        {
            var users = _templates.Where(t => t.PlcTypeName != null
                    && PlcTypeFiles.Closure(new[] { t.PlcTypeName }, _plcTypes, out _).Any(p => Same(p.Name, plcType)))
                .Select(t => t.TypeKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return users.Count == 0 ? "— (unused)" : string.Join(", ", users);
        }

        // ------------------------------------------------------------------ type list

        private void TypeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;
            string? key = (TypeList.SelectedItem as TypeItem)?.TypeKey;
            if (Same(key, _currentType))
                return;
            if (IsDirty() && !Confirm("Discard the unsaved changes of " + _currentType + "?", "Tag templates"))
            {
                _loading = true;
                TypeList.SelectedItem = TypeList.Items.Cast<TypeItem>().FirstOrDefault(i => Same(i.TypeKey, _currentType));
                _loading = false;
                return;
            }
            ShowType(key);
        }

        private void ShowType(string? typeKey)
        {
            _currentType = typeKey;
            _rows.Clear();
            TemplatePanel.IsEnabled = typeKey != null;
            if (typeKey == null)
            {
                TypeHeader.Text = "Select a module type, or add one.";
                UpdatePreview();
                return;
            }
            CatalogEntry? type = _types.FirstOrDefault(t => Same(t.TypeKey, typeKey));
            string details = type == null
                ? "NOT in the catalog types"
                : string.Join("  ", new[] { type.Description, type.Mlfb.Length > 0 ? "(" + type.Mlfb + ")" : string.Empty }.Where(p => !string.IsNullOrWhiteSpace(p)));
            TypeHeader.Text = details.Length == 0 ? typeKey : $"{typeKey}  —  {details}";
            foreach (TagTemplate t in _templates.Where(t => Same(t.TypeKey, typeKey)))
                _rows.Add(TemplateRow.From(t));
            UpdatePreview();
        }

        private void AddType_Click(object sender, RoutedEventArgs e)
        {
            string key = (AddTypeBox.Text ?? string.Empty).Trim();
            CatalogEntry? type = _types.FirstOrDefault(t => Same(t.TypeKey, key));
            if (type == null)
            {
                _status($"'{key}' is not a type of the catalog.", true);
                return;
            }
            _addedTypes.Add(type.TypeKey);
            AddTypeBox.Text = string.Empty;
            Reload(type.TypeKey);
            _status($"{type.TypeKey}: add its templates and save.", false);
        }

        private void DeleteType_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null || _currentType == null)
                return;
            string key = _currentType;
            if (!Confirm($"Delete all tag templates of {key}?\n\nThe PLC data types stay (use 'Delete unused' to remove them).", "Delete templates"))
                return;
            int count;
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                count = CatalogDatabase.DeleteTagTemplates(db, key);
            _addedTypes.Remove(key);
            _currentType = null;
            Reload(null);
            _status($"{count} template(s) of {key} deleted from the catalog source.", false);
        }

        // ------------------------------------------------------------------ templates of one type

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null || _currentType == null)
                return;
            TemplateGrid.CommitEdit(DataGridEditingUnit.Row, true);
            List<TagTemplate>? templates = FromRows(_currentType, out List<string> errors);
            if (templates == null)
            {
                ShowErrors("The templates are not valid", errors,
                    errors.Any(m => m.Contains("PLC data type")) ? "Import the missing PLC data types with 'Import from folder…' first." : null);
                return;
            }
            try
            {
                using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
                if (templates.Count == 0)
                    CatalogDatabase.DeleteTagTemplates(db, _currentType);
                else
                    CatalogDatabase.SaveTagTemplates(db, templates, Array.Empty<PlcTypeDefinition>());
            }
            catch (InvalidDataException ex)
            {
                ShowErrors("The templates are not valid", ex.Message.Split('\n').Skip(1).Select(l => l.Trim()).ToList(),
                    ex.Message.Contains("PLC data type") ? "Import the missing PLC data types with 'Import from folder…' first." : null);
                return;
            }
            Reload(_currentType);
            _status($"{_currentType}: {templates.Count} template(s) saved. Publish the catalog to make them available.", false);
        }

        private void Discard_Click(object sender, RoutedEventArgs e) => ShowType(_currentType);

        private void TemplateGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) =>
            Dispatcher.BeginInvoke(new Action(UpdatePreview));

        private void UpdatePreview()
        {
            if (_currentType == null)
            {
                PreviewText.Text = string.Empty;
                return;
            }
            TemplateRow? first = _rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Name));
            string example = first == null
                ? string.Empty
                : $"  ·  e.g. module UM1 of device 122PN → {first.Name.Replace(TagTemplate.NamePlaceholder, "UM1").Replace(TagTemplate.DevicePlaceholder, "122PN")}";
            PreviewText.Text = $"{_rows.Count} template(s){(IsDirty() ? " (not saved)" : string.Empty)}{example}";
        }

        /// <summary>The grid rows as templates of <paramref name="typeKey"/>; null when a row is not valid.</summary>
        private List<TagTemplate>? FromRows(string typeKey, out List<string> errors)
        {
            errors = new List<string>();
            var templates = new List<TagTemplate>();
            int n = 0;
            foreach (TemplateRow row in _rows)
            {
                n++;
                if (string.IsNullOrWhiteSpace(row.Name) && string.IsNullOrWhiteSpace(row.DataType))
                    continue; // empty new row
                if (!TagTemplateExpander.TryParseOffset(row.Offset, out int byteOffset, out int bitOffset))
                {
                    errors.Add($"Row {n} ({row.Name}): offset '{row.Offset}' is not 'byte' or 'byte.bit'.");
                    continue;
                }
                templates.Add(new TagTemplate
                {
                    TypeKey = typeKey,
                    Name = (row.Name ?? string.Empty).Trim(),
                    IoType = (row.IoType ?? "I").Trim().ToUpperInvariant(),
                    ByteOffset = byteOffset,
                    BitOffset = bitOffset,
                    DataType = (row.DataType ?? string.Empty).Trim(),
                    TagTable = (row.TagTable ?? string.Empty).Trim(),
                    Comment = (row.Comment ?? string.Empty).Trim(),
                });
            }
            // Same checks as on save, against the catalog as it is now.
            errors.AddRange(CatalogDatabase.ValidateTagTemplates(templates, _types, _plcTypes));
            return errors.Count == 0 ? templates : null;
        }

        private bool IsDirty()
        {
            if (_currentType == null)
                return false;
            var saved = _templates.Where(t => Same(t.TypeKey, _currentType)).Select(TemplateRow.From).Select(r => r.Key).ToList();
            var now = _rows.Where(r => !string.IsNullOrWhiteSpace(r.Name) || !string.IsNullOrWhiteSpace(r.DataType)).Select(r => r.Key).ToList();
            return !saved.SequenceEqual(now);
        }

        // ------------------------------------------------------------------ CSV

        private void ImportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var dialog = new OpenFileDialog { Filter = "Tag templates (*.csv)|*.csv|All files (*.*)|*.*", Title = "Import tag templates" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            var errors = new List<string>();
            List<TagTemplate> templates = TagTemplateCsv.Read(dialog.FileName, errors);
            if (errors.Count > 0)
            {
                ShowErrors("The file has errors; nothing was imported", errors);
                return;
            }

            // PLC data types the file needs and the catalog does not have: from a folder of XML exports.
            var used = templates.Select(t => t.PlcTypeName).Where(n => n != null).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            PlcTypeFiles.Closure(used, _plcTypes, out List<string> missing);
            var plcTypes = new List<PlcTypeDefinition>();
            if (missing.Count > 0)
            {
                MessageBox.Show(Window.GetWindow(this), "The templates use PLC data types that are not in the catalog:\n\n  " +
                                string.Join("\n  ", missing) + "\n\nChoose the folder with their XML exports.",
                    "Import tag templates", MessageBoxButton.OK, MessageBoxImage.Information);
                var folder = new OpenFolderDialog { Title = "Folder with the PLC data type XML exports" };
                if (folder.ShowDialog(Window.GetWindow(this)) != true)
                    return;
                List<PlcTypeDefinition> available = PlcTypeFiles.ReadFolderForCatalog(folder.FolderName);
                plcTypes = PlcTypeFiles.Closure(used, available.Concat(_plcTypes.Where(p => !available.Any(a => Same(a.Name, p.Name)))).ToList(), out _)
                    .Where(p => available.Any(a => Same(a.Name, p.Name))).ToList();
            }
            try
            {
                using SqliteConnection db = CatalogDatabase.Open(_sourcePath);
                CatalogDatabase.SaveTagTemplates(db, templates, plcTypes);
            }
            catch (InvalidDataException ex)
            {
                ShowErrors("Nothing was imported", ex.Message.Split('\n').Skip(1).Select(l => l.Trim()).ToList());
                return;
            }
            int typeCount = templates.Select(t => t.TypeKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Reload(templates.FirstOrDefault()?.TypeKey);
            _status($"{templates.Count} template(s) of {typeCount} type(s) imported, {plcTypes.Count} PLC data type(s) added or updated. " +
                    "Publish the catalog to make them available.", false);
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog { Filter = "Tag templates (*.csv)|*.csv", FileName = "TagTemplates.csv", Title = "Export tag templates" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            TagTemplateCsv.Write(dialog.FileName, _templates);
            _status($"{_templates.Count} template(s) written to {dialog.FileName}.", false);
        }

        // ------------------------------------------------------------------ PLC data types

        private void ImportPlcTypes_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            var folder = new OpenFolderDialog { Title = "Folder with the PLC data type XML exports (e.g. <P>\\Program\\types)" };
            if (folder.ShowDialog(Window.GetWindow(this)) != true)
                return;
            List<PlcTypeDefinition> available;
            try
            {
                available = PlcTypeFiles.ReadFolderForCatalog(folder.FolderName);
            }
            catch (InvalidDataException ex)
            {
                _status(ex.Message, true);
                return;
            }

            // The types the templates use (saved ones and the grid being edited), plus the types already in
            // the catalog (updated from the folder).
            List<TagTemplate> current = _currentType == null ? new List<TagTemplate>() : FromRowsLoose(_currentType);
            var used = _templates.Concat(current).Select(t => t.PlcTypeName).Where(n => n != null).Select(n => n!)
                .Concat(_plcTypes.Select(p => p.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<PlcTypeDefinition> import = PlcTypeFiles.Closure(used, available, out List<string> missing);
            missing = missing.Where(m => !_plcTypes.Any(p => Same(p.Name, m))).ToList();
            if (import.Count == 0)
            {
                // No template uses them yet (e.g. a new catalog): offer the whole folder, so the types can be
                // loaded first and the templates written afterwards.
                if (available.Count == 0)
                {
                    _status($"No PLC data type XML found in {folder.FolderName}.", true);
                    return;
                }
                if (!Confirm($"No tag template uses the {available.Count} PLC data type(s) of this folder yet.\n\n" +
                             "Import all of them into the catalog? ('Delete unused' removes the ones no template uses later.)",
                        "Import PLC data types"))
                    return;
                import = available;
                missing = new List<string>();
            }
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                CatalogDatabase.SaveTagTemplates(db, Array.Empty<TagTemplate>(), import);
            Reload(_currentType);
            _status($"{import.Count} PLC data type(s) added or updated: {string.Join(", ", import.Select(p => p.Name))}." +
                    (missing.Count > 0 ? $" Still missing: {string.Join(", ", missing)}." : string.Empty), missing.Count > 0);
        }

        private void DeleteUnusedPlcTypes_Click(object sender, RoutedEventArgs e)
        {
            if (_sourcePath == null)
                return;
            List<string> unused;
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                unused = CatalogDatabase.UnusedPlcTypes(db);
            if (unused.Count == 0)
            {
                _status("Every PLC data type of the catalog is used by a template.", false);
                return;
            }
            if (!Confirm("Delete these PLC data types (no template uses them)?\n\n  " + string.Join("\n  ", unused), "Delete unused PLC data types"))
                return;
            int count;
            using (SqliteConnection db = CatalogDatabase.Open(_sourcePath))
                count = CatalogDatabase.DeletePlcTypes(db, unused);
            Reload(_currentType);
            _status($"{count} PLC data type(s) deleted from the catalog source.", false);
        }

        /// <summary>The grid rows as templates, skipping invalid ones (only to know which PLC types they name).</summary>
        private List<TagTemplate> FromRowsLoose(string typeKey) =>
            _rows.Where(r => !string.IsNullOrWhiteSpace(r.DataType))
                .Select(r => new TagTemplate { TypeKey = typeKey, Name = r.Name ?? string.Empty, DataType = r.DataType!.Trim() })
                .ToList();

        // ------------------------------------------------------------------ helpers

        private bool Confirm(string text, string title) =>
            MessageBox.Show(Window.GetWindow(this), text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

        private void ShowErrors(string title, IReadOnlyList<string> errors, string? hint = null)
        {
            string text = string.Join("\n", errors.Where(l => l.Length > 0).Take(20)) +
                          (errors.Count > 20 ? $"\n… {errors.Count - 20} more" : string.Empty) +
                          (hint == null ? string.Empty : "\n\n" + hint);
            _status($"{title}: {errors.FirstOrDefault()}", true);
            MessageBox.Show(Window.GetWindow(this), text, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private sealed record TypeItem(string TypeKey, int Count)
        {
            public string Display => Count == 0 ? $"{TypeKey}  (new)" : $"{TypeKey}  ({Count})";
        }

        private sealed record PlcTypeRow(string Name, string GroupPath, string UsedBy);

        /// <summary>One editable grid row (offset as text: "4" or "4.2").</summary>
        public sealed class TemplateRow
        {
            public string Name { get; set; } = string.Empty;
            public string IoType { get; set; } = "I";
            public string Offset { get; set; } = "0";
            public string DataType { get; set; } = string.Empty;
            public string TagTable { get; set; } = string.Empty;
            public string Comment { get; set; } = string.Empty;

            internal string Key => string.Join("\u0001", Name?.Trim(), IoType?.Trim(), Offset?.Trim(), DataType?.Trim(), TagTable?.Trim(), Comment?.Trim());

            internal static TemplateRow From(TagTemplate t) => new()
            {
                Name = t.Name,
                IoType = t.IoType,
                Offset = t.BitOffset > 0 ? $"{t.ByteOffset}.{t.BitOffset}" : t.ByteOffset.ToString(),
                DataType = t.DataType,
                TagTable = t.TagTable,
                Comment = t.Comment,
            };
        }
    }
}
