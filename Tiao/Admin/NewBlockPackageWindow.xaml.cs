using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Services;

namespace Tiao.Admin
{
    /// <summary>
    /// Builds a block package (ROADMAP B2) from root blocks of a project's program; with an existing
    /// package it makes a new version of it (same id, roots and included DBs preselected).
    /// </summary>
    public partial class NewBlockPackageWindow : Window
    {
        private readonly string _sourceDb;
        private readonly BlockPackageDefinition? _existing;
        private ProgramDbContent? _content;
        private ProgramGraph? _graph;
        private List<BlockItem> _allBlocks = new();
        private readonly HashSet<string> _includedDbs = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _includedTables = new(StringComparer.OrdinalIgnoreCase);
        private BlockClosure? _closure;
        private bool _loading;

        public NewBlockPackageWindow(string sourceDb, BlockPackageDefinition? existing = null)
        {
            InitializeComponent();
            _sourceDb = sourceDb;
            _existing = existing;

            List<string> projects = TiaoPaths.ListProjects().Where(p => File.Exists(TiaoPaths.ProgramBlocksDb(p))).ToList();
            ProjectBox.ItemsSource = projects;

            if (existing != null)
            {
                Title = $"New version of block package '{existing.Id}'";
                IdBox.Text = existing.Id;
                IdBox.IsReadOnly = true;
                NameBox.Text = existing.Name;
                DescriptionBox.Text = existing.Description;
                VersionBox.Text = BlockPackageService.NextVersion(existing.Version);
                foreach (BlockPackageMember m in existing.Members.Where(m => m.Role == BlockPackageRoles.GlobalDb))
                    _includedDbs.Add(m.Name);
                foreach (BlockPackageMember m in existing.Members.Where(m => m.Role == BlockPackageRoles.TagTable))
                    _includedTables.Add(m.Name);

                string? project = projects.FirstOrDefault(p => string.Equals(
                    Path.GetFullPath(TiaoPaths.ProgramProjectDir(p)).TrimEnd('\\'),
                    Path.GetFullPath(existing.SourceProgram).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
                if (project != null)
                    ProjectBox.SelectedItem = project;
                else if (Directory.Exists(existing.SourceProgram))
                    LoadProgram(existing.SourceProgram);
            }
            else if (projects.Count > 0)
            {
                ProjectBox.SelectedIndex = 0;
            }
        }

        public string? SavedPackageId { get; private set; }

        // ------------------------------------------------------------------ program and PLC

        private void ProjectBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProjectBox.SelectedItem is string project)
                LoadProgram(TiaoPaths.ProgramProjectDir(project));
        }

        private void BrowseProgram_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Program database (ProgramBlocks.db)|ProgramBlocks.db|Database (*.db)|*.db", Title = "ProgramBlocks.db" };
            if (dialog.ShowDialog(this) == true)
            {
                ProjectBox.SelectedItem = null;
                LoadProgram(Path.GetDirectoryName(dialog.FileName)!);
            }
        }

        private void LoadProgram(string programDir)
        {
            try
            {
                _content = ProgramDbService.Read(programDir);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                _content = null;
                ProgramText.Text = ex.Message;
                return;
            }
            ProgramCheck check = ProgramDbService.Check(_content);
            ProgramText.Text = check.IsClean
                ? programDir
                : $"{programDir}  —  {check.Missing.Count} XML missing, {check.Changed.Count} changed: extract the program again";

            List<string> plcs = BlockDependencyService.Devices(_content);
            _loading = true;
            PlcBox.ItemsSource = plcs;
            _loading = false;
            PlcBox.SelectedItem = _existing != null && plcs.Contains(_existing.SourcePlc, StringComparer.OrdinalIgnoreCase)
                ? plcs.First(p => string.Equals(p, _existing.SourcePlc, StringComparison.OrdinalIgnoreCase))
                : plcs.FirstOrDefault();
        }

        private void PlcBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || _content == null || PlcBox.SelectedItem is not string plc)
                return;
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                _graph = BlockDependencyService.Load(_content, plc);
            }
            finally
            {
                Cursor = null;
            }
            _allBlocks = _graph.Elements
                .Where(el => el.Kind != "TagTable" && el.BlockType != "InstanceDB")
                .Select(el => new BlockItem(el))
                .ToList();
            ApplyFilter();

            if (_existing != null)
            {
                foreach (BlockItem item in BlockList.Items.Cast<BlockItem>()
                             .Where(i => _existing.Roots.Contains(i.Element.Name, StringComparer.OrdinalIgnoreCase)))
                    BlockList.SelectedItems.Add(item);
            }
            UpdatePreview();
        }

        // ------------------------------------------------------------------ roots and DBs

        private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            HashSet<BlockItem> selected = BlockList.SelectedItems.Cast<BlockItem>().ToHashSet();
            string filter = FilterBox.Text.Trim();
            _loading = true;
            BlockList.ItemsSource = _allBlocks
                .Where(b => filter.Length == 0 || b.Display.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (BlockItem item in BlockList.Items.Cast<BlockItem>().Where(selected.Contains))
                BlockList.SelectedItems.Add(item);
            _loading = false;
        }

        /// <summary>Roots = selected items (hidden by the filter too).</summary>
        private List<string> Roots() => _allBlocks.Where(b => b.IsRoot).Select(b => b.Element.Name).ToList();

        private void BlockList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;
            foreach (BlockItem item in e.AddedItems.OfType<BlockItem>())
                item.IsRoot = true;
            foreach (BlockItem item in e.RemovedItems.OfType<BlockItem>())
                item.IsRoot = false;

            List<string> roots = Roots();
            if (_existing == null && roots.Count == 1 && IdBox.Text.Length == 0)
            {
                string name = roots[0];
                IdBox.Text = name.StartsWith("FB_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("FC_", StringComparison.OrdinalIgnoreCase)
                    ? name.Substring(3)
                    : name;
            }
            UpdatePreview();
        }

        private void DbCheck_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as CheckBox)?.DataContext is DbItem db)
            {
                HashSet<string> set = db.IsTagTable ? _includedTables : _includedDbs;
                if (db.Included) set.Add(db.Name); else set.Remove(db.Name);
                UpdatePreview();
            }
        }

        private void UpdatePreview()
        {
            _closure = null;
            CreateButton.IsEnabled = false;
            List<string> roots = Roots();
            if (_graph == null || roots.Count == 0)
            {
                PreviewBox.Text = "Choose one or more root blocks.";
                DbList.ItemsSource = null;
                return;
            }

            BlockClosure closure;
            try
            {
                // Only DBs and tag tables the package really uses can be included.
                var usable = new HashSet<string>(BlockDependencyService.Closure(_graph, roots).GlobalDbs.Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
                List<string> dbs = _includedDbs.Where(usable.Contains).ToList();
                // Tables used with these DBs (including a table only adds PLC data types, never more tags).
                SortedSet<string> usedTables = BlockDependencyService.Closure(_graph, roots, dbs).UsedTagTables;
                closure = BlockDependencyService.Closure(_graph, roots, dbs,
                    _includedTables.Where(t => usedTables.Contains(t) && _graph.TagTables.ContainsKey(t)));
            }
            catch (ArgumentException ex)
            {
                PreviewBox.Text = ex.Message;
                DbList.ItemsSource = null;
                return;
            }

            _closure = closure;
            DbList.ItemsSource = closure.Members.Where(m => m.BlockType == "GlobalDB" && !closure.Roots.Contains(m)).Select(m => m.Name)
                .Concat(closure.GlobalDbs.Select(d => d.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(n => new DbItem(n, false, _includedDbs.Contains(n)))
                .Concat(closure.UsedTagTables
                    .Where(t => _graph.TagTables.ContainsKey(t))
                    .Select(t => new DbItem(t, true, _includedTables.Contains(t))))
                .ToList();
            PreviewBox.Text = Describe(closure);
            CreateButton.IsEnabled = true;
        }

        private static string Describe(BlockClosure c)
        {
            var lines = new List<string> { $"Members ({c.Members.Count}):" };
            lines.AddRange(c.Members.Select(m => $"  {(c.Roots.Contains(m) ? "ROOT" : "    ")} {m.Label,-42} {m.Spec.GroupPath}"));
            lines.Add(string.Empty);
            lines.Add("Requirements (the project must provide them; instance DBs are created by generation):");
            if (c.GlobalDbs.Count > 0)
                lines.Add($"  Global DBs: {string.Join(", ", c.GlobalDbs.Select(d => d.Name))}");
            if (c.InstanceDbs.Count > 0)
                lines.Add($"  Instance DBs (created per project): {string.Join(", ", c.InstanceDbs.Select(d => d.Name))}");
            foreach (IGrouping<string, KeyValuePair<string, string>> table in c.Tags.GroupBy(t => t.Value))
                lines.Add($"  Tags of '{table.Key}': {string.Join(", ", table.Select(t => t.Key))}");
            if (c.Constants.Count > 0)
                lines.Add($"  Constants: {string.Join(", ", c.Constants.Keys)}");
            if (c.SystemConstants.Count > 0)
                lines.Add($"  Hardware identifiers: {string.Join(", ", c.SystemConstants)}");
            if (c.SystemInstanceDbs.Count > 0)
                lines.Add($"  System instruction DBs: {string.Join(", ", c.SystemInstanceDbs.Select(p => $"{p.Key} ({p.Value})"))}");
            if (lines[lines.Count - 1].StartsWith("Requirements", StringComparison.Ordinal))
                lines.Add("  none");
            foreach ((ProgramElement user, string name) in c.Missing)
                lines.Add($"WARNING: {user.Name} uses '{name}', not found in the program.");
            return string.Join(Environment.NewLine, lines);
        }

        // ------------------------------------------------------------------ save

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            if (_content == null || _graph == null || _closure == null)
                return;
            if (!ProgramDbService.Check(_content).IsClean)
            {
                MessageBox.Show(this, "Some XML files of this program are missing or were changed after the extraction. Extract the program again first.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string id = IdBox.Text.Trim();
            if (!BlockPackageService.IsValidId(id))
            {
                MessageBox.Show(this, "Give the package an id: letters, digits, '_', '-' or '.'.", Title);
                return;
            }

            try
            {
                if (_existing == null)
                {
                    using var db = CatalogDatabase.Open(_sourceDb);
                    if (CatalogDatabase.LoadBlockPackages(db).Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) &&
                        MessageBox.Show(this, $"Block package '{id}' already exists. Replace it?", Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }

                BlockPackageDraft draft = BlockPackageService.FromProgram(_content, _graph.Device, Roots(),
                    _closure.Members.Where(m => m.BlockType == "GlobalDB" && !_closure.Roots.Contains(m)).Select(m => m.Name).ToList(),
                    id, NameBox.Text, VersionBox.Text, DescriptionBox.Text,
                    _closure.Members.Where(m => m.Kind == "TagTable").Select(m => m.Name).ToList());
                BlockPackageService.Save(_sourceDb, draft);
                if (draft.Warnings.Count > 0)
                    MessageBox.Show(this, string.Join(Environment.NewLine, draft.Warnings), "Package saved with warnings",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                SavedPackageId = draft.Package.Id;
                DialogResult = true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Package not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private sealed class BlockItem
        {
            public BlockItem(ProgramElement element)
            {
                Element = element;
                Display = $"{(element.Kind == "Type" ? "UDT" : element.BlockType),-9} {element.Name}   ({element.Spec.GroupPath})";
            }

            public ProgramElement Element { get; }
            public string Display { get; }
            public bool IsRoot { get; set; }
            public override string ToString() => Display;
        }

        /// <summary>Global DB or tag table the administrator can include.</summary>
        private sealed class DbItem
        {
            public DbItem(string name, bool isTagTable, bool included)
            {
                Name = name;
                IsTagTable = isTagTable;
                Included = included;
            }

            public string Name { get; }
            public bool IsTagTable { get; }
            public string Display => (IsTagTable ? "Tag table  " : "Global DB  ") + Name;
            public bool Included { get; set; }
        }
    }
}
