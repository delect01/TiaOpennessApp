using TiaOpennessApp.Services;

namespace Tiao
{
    /// <summary>What the pages need from the main window.</summary>
    public interface IShell
    {
        TiaoSettings Settings { get; }

        /// <summary>Project selected in the header (folder name under the data root), or null.</summary>
        string? CurrentProject { get; }

        bool IsBusy { get; }

        /// <summary>Selects a project (refreshing the list first, e.g. after an extraction created it).</summary>
        void SelectProject(string? project);

        /// <summary>Re-reads the project list (after the data root or the projects changed).</summary>
        void RefreshProjects();

        /// <summary>
        /// Runs an engine command with its output in the log panel. Returns the exit code, or null
        /// when it could not start (no engine, already busy).
        /// </summary>
        Task<int?> RunEngineAsync(string title, params string[] args);

        /// <summary>Saves the shared settings, reporting a failure in the status bar.</summary>
        void SaveSettings();

        void SetStatus(string text);
    }
}
