using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tiao.Pages;
using TiaOpennessApp.Services;
using TiaOpennessApp.Wpf;

namespace Tiao
{
    public partial class MainWindow : Window, IShell
    {
        private const string LastProjectKey = "App:LastProject";
        private const string LastPageKey = "App:LastPage";

        private readonly EngineRunner _engine = new EngineRunner();
        private readonly Dictionary<string, UserControl> _pages = new Dictionary<string, UserControl>();
        private readonly ConcurrentQueue<string> _pendingLines = new ConcurrentQueue<string>();
        private readonly DispatcherTimer _logTimer;
        private bool _loadingProjects;

        public MainWindow()
        {
            Settings = TiaoSettings.Load(); // before InitializeComponent: its events may already use it
            if (LegacySettings.ImportOnce(Settings))
                SaveSettings();
            InitializeComponent();

            // Engine output arrives on background threads: queue it and flush it to the log a few times a second.
            _logTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => FlushLog(), Dispatcher);
            _logTimer.Start();

            RefreshProjects();
            SelectProject(Settings.GetRemembered(LastProjectKey));
            ApplyMode();
            string? lastPage = Settings.GetRemembered(LastPageKey);
            NavList.SelectedItem = NavList.Items.Cast<ListBoxItem>()
                .FirstOrDefault(i => (string)i.Tag == lastPage && i.Visibility == Visibility.Visible) ?? NavList.Items[0];

            string? engine = EngineRunner.Locate(Settings);
            SetStatus(engine == null
                ? $"Engine {EngineRunner.EngineFileName} not found: build it with build.bat (TIA functions are disabled)."
                : $"Engine: {engine}");
            Closing += OnClosing;
        }

        public TiaoSettings Settings { get; }

        public string? CurrentProject => ProjectBox.SelectedItem as string;

        public bool IsBusy => _engine.IsRunning;

        // ------------------------------------------------------------------ projects

        public void RefreshProjects()
        {
            string? selected = CurrentProject;
            _loadingProjects = true;
            try
            {
                List<string> projects;
                try
                {
                    projects = TiaoPaths.ListProjects();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    projects = new List<string>();
                    SetStatus($"Cannot read the data root: {ex.Message}");
                }
                ProjectBox.ItemsSource = projects;
                ProjectBox.SelectedItem = projects.FirstOrDefault(p => string.Equals(p, selected, StringComparison.OrdinalIgnoreCase));
                RootText.Text = "Data: " + TiaoPaths.ResolveRoot(Settings);
            }
            finally
            {
                _loadingProjects = false;
            }
            NotifyPagesProjectChanged();
        }

        public void SelectProject(string? project)
        {
            if (project != null && !((IEnumerable<string>)ProjectBox.ItemsSource).Contains(project, StringComparer.OrdinalIgnoreCase))
                RefreshProjects();
            var items = (IEnumerable<string>)ProjectBox.ItemsSource;
            string? match = project == null ? null : items.FirstOrDefault(p => string.Equals(p, project, StringComparison.OrdinalIgnoreCase));
            if (string.Equals(match, CurrentProject, StringComparison.OrdinalIgnoreCase))
                NotifyPagesProjectChanged(); // same project, new content (e.g. after an extraction)
            else
                ProjectBox.SelectedItem = match;
        }

        private void ProjectBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingProjects)
                return;
            Settings.Remember(LastProjectKey, CurrentProject);
            SaveSettings();
            NotifyPagesProjectChanged();
        }

        private void RefreshProjects_Click(object sender, RoutedEventArgs e) => RefreshProjects();

        private void NotifyPagesProjectChanged()
        {
            foreach (UserControl page in _pages.Values)
                (page as IProjectAware)?.OnProjectChanged(CurrentProject);
        }

        // ------------------------------------------------------------------ mode (ROADMAP R3: Admin = valid private catalog key)

        /// <summary>Pages only administrators see.</summary>
        private static readonly HashSet<string> AdminPages = new HashSet<string>
        {
            "hardware", "program", "catalog", "catalogtypes", "conversions",
        };

        /// <summary>Pages that fill the whole area (no outer scroll bar).</summary>
        private static readonly HashSet<string> FullPages = new HashSet<string> { "editor", "catalog" };

        public bool IsAdmin { get; private set; }

        /// <summary>Re-reads the Admin mode and shows / hides the administrator pages.</summary>
        public void ApplyMode()
        {
            AdminCheck mode = TiaoAdmin.Check(Settings);
            IsAdmin = mode.IsAdmin;
            ModeText.Text = mode.IsAdmin ? "Administrator" : "User";
            ModeText.ToolTip = mode.Description;
            ThemeBrushes.Set(ModeText, mode.IsAdmin ? ThemeBrushes.SuccessKey : ThemeBrushes.NormalKey);
            foreach (ListBoxItem item in NavList.Items)
                item.Visibility = AdminPages.Contains((string)item.Tag) && !IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            if (NavList.SelectedItem is ListBoxItem selected && selected.Visibility != Visibility.Visible)
                NavList.SelectedIndex = 0;
        }

        // ------------------------------------------------------------------ navigation

        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (NavList.SelectedItem is not ListBoxItem item || PageHost == null)
                return;
            string key = (string)item.Tag;
            if (!_pages.TryGetValue(key, out UserControl? page))
            {
                page = key switch
                {
                    "editor" => new Editor.EditorView(this),
                    "hardware" => new HardwarePage(this),
                    "program" => new ProgramPage(this),
                    "catalog" => new Admin.CatalogAdminView(this),
                    "catalogtypes" => new CatalogPage(this),
                    "conversions" => new ConversionsPage(this),
                    "settings" => new SettingsPage(this),
                    _ => new ProjectsPage(this),
                };
                _pages[key] = page;
                (page as IProjectAware)?.OnProjectChanged(CurrentProject);
            }

            bool full = FullPages.Contains(key);
            PageHost.Content = full ? null : page;
            FullPageHost.Content = full ? page : null;
            PageScroller.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
            FullPageHost.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
            // Full pages need the room: the log comes back when the engine runs (or with "Show log").
            ShowLog(!full && !_logHiddenByUser || _engine.IsRunning);
            Settings.Remember(LastPageKey, key);
        }

        // ------------------------------------------------------------------ log panel

        private bool _logHiddenByUser;
        private GridLength _logHeight = new GridLength(200);

        private void ShowLog(bool show)
        {
            bool visible = LogPanel.Visibility == Visibility.Visible;
            if (show == visible)
                return;
            if (!show)
                _logHeight = LogRow.Height;
            LogPanel.Visibility = LogSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            LogRow.MinHeight = show ? 80 : 0;
            LogRow.Height = show ? _logHeight : new GridLength(0);
            SplitterRow.Height = new GridLength(show ? 6 : 0);
            ShowLogButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        private void HideLog_Click(object sender, RoutedEventArgs e)
        {
            _logHiddenByUser = true;
            ShowLog(false);
        }

        private void ShowLog_Click(object sender, RoutedEventArgs e)
        {
            _logHiddenByUser = false;
            ShowLog(true);
        }

        // ------------------------------------------------------------------ engine

        public async Task<int?> RunEngineAsync(string title, params string[] args)
        {
            if (_engine.IsRunning)
            {
                MessageBox.Show(this, "The engine is already running. Wait for it to finish or stop it.", App.Title);
                return null;
            }
            string? enginePath = EngineRunner.Locate(Settings);
            if (enginePath == null)
            {
                MessageBox.Show(this, $"{EngineRunner.EngineFileName} was not found. Build the solution with build.bat.", App.Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            SetBusy(true, title);
            ShowLog(true);
            AppendLog($"── {DateTime.Now:HH:mm:ss}  {title}");
            AppendLog("   " + EngineRunner.Describe(args));
            DateTime started = DateTime.Now;
            int exitCode;
            try
            {
                exitCode = await _engine.RunAsync(enginePath, args, line => _pendingLines.Enqueue(line));
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is IOException)
            {
                FlushLog();
                AppendLog($"ERROR: the engine could not be started: {ex.Message}");
                SetBusy(false, null);
                SetStatus($"{title}: the engine could not be started.");
                return null;
            }
            FlushLog();

            string result = exitCode switch
            {
                0 => "finished OK",
                1 => "finished with ERRORS",
                2 => "wrong parameters",
                _ => $"stopped (exit code {exitCode})",
            };
            AppendLog($"── {title}: {result} ({(DateTime.Now - started).TotalSeconds:0}s)");
            AppendLog(string.Empty);
            SetBusy(false, null);
            SetStatus($"{title}: {result}.");
            ThemeBrushes.Set(StatusText, exitCode == 0 ? ThemeBrushes.SuccessKey : ThemeBrushes.ErrorKey);
            return exitCode;
        }

        private void SetBusy(bool busy, string? title)
        {
            CancelButton.IsEnabled = busy;
            LogHeader.Text = busy ? $"Log — running: {title}" : "Log";
            foreach (UserControl page in _pages.Values)
                (page as IProjectAware)?.OnBusyChanged(busy);
            if (busy)
            {
                ThemeBrushes.Set(StatusText, ThemeBrushes.NormalKey);
                StatusText.Text = $"Running: {title}…";
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (!_engine.IsRunning)
                return;
            if (MessageBox.Show(this, "Stop the engine? A TIA project it is writing may be left incomplete.", App.Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                _engine.Cancel();
                AppendLog("── stopped by the user");
            }
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (!_engine.IsRunning)
                return;
            if (MessageBox.Show(this, "The engine is still running. Stop it and close?", App.Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _engine.Cancel();
        }

        // ------------------------------------------------------------------ log

        private void FlushLog()
        {
            if (_pendingLines.IsEmpty)
                return;
            var text = new StringBuilder();
            while (_pendingLines.TryDequeue(out string? line))
                text.AppendLine(line);
            LogBox.AppendText(text.ToString());
            LogBox.ScrollToEnd();
        }

        private void AppendLog(string line)
        {
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        }

        private void CopyLog_Click(object sender, RoutedEventArgs e)
        {
            if (LogBox.Text.Length > 0)
                Clipboard.SetText(LogBox.Text);
        }

        private void SaveLog_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"tiao_{DateTime.Now:yyyyMMdd_HHmmss}.log",
                Filter = "Log (*.log)|*.log|Text (*.txt)|*.txt",
            };
            if (dialog.ShowDialog(this) == true)
                File.WriteAllText(dialog.FileName, LogBox.Text, Encoding.UTF8);
        }

        private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

        // ------------------------------------------------------------------ misc

        public void SaveSettings()
        {
            try
            {
                Settings.Save();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus($"Settings not saved: {ex.Message}");
            }
        }

        public void SetStatus(string text)
        {
            ThemeBrushes.Set(StatusText, ThemeBrushes.NormalKey);
            StatusText.Text = text;
        }
    }
}
