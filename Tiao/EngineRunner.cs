using System.Diagnostics;
using System.IO;
using System.Text;
using TiaOpennessApp.Services;

namespace Tiao
{
    /// <summary>
    /// Runs the net48 engine (TiaOpennessApp.exe, the CLI) as a child process and streams its
    /// output line by line. TIA Portal Openness V21 only exists for .NET Framework 4.8, so all TIA
    /// work goes through it. Exit codes of the TIAO commands: 0 ok, 1 failed, 2 wrong usage.
    /// </summary>
    public sealed class EngineRunner
    {
        public const string EngineFileName = "TiaOpennessApp.exe";
        public const string EnginePathKey = "Engine:Path";

        private Process? _process;

        public bool IsRunning => _process != null;

        /// <summary>
        /// Engine location: the path saved in the settings, then an "engine" folder next to TIAO.exe
        /// (installed), then the engine build of the source tree (development).
        /// </summary>
        public static string? Locate(TiaoSettings settings)
        {
            string? configured = settings.GetRemembered(EnginePathKey);
            if (configured != null && File.Exists(configured))
                return configured;

            string installed = Path.Combine(AppContext.BaseDirectory, "engine", EngineFileName);
            if (File.Exists(installed))
                return installed;

            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                if (!File.Exists(Path.Combine(dir.FullName, "TiaOpennessApp.csproj")))
                    continue;
                foreach (string config in new[] { "Debug", "Release" })
                {
                    string dev = Path.Combine(dir.FullName, "bin", config, "net48", EngineFileName);
                    if (File.Exists(dev))
                        return dev;
                }
            }
            return null;
        }

        /// <summary>Runs the engine with <paramref name="args"/>; each output line goes to <paramref name="onLine"/>.</summary>
        public async Task<int> RunAsync(string enginePath, IReadOnlyList<string> args, Action<string> onLine)
        {
            if (_process != null)
                throw new InvalidOperationException("The engine is already running.");

            var info = new ProcessStartInfo(enginePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(enginePath)!,
            };
            foreach (string arg in args)
                info.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };

            _process = process;
            try
            {
                process.Start();
                process.StandardInput.Close(); // the CLI never waits for keys; a closed stdin makes sure
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.WaitForExitAsync();
                process.WaitForExit(); // flushes the asynchronous output readers
                return process.ExitCode;
            }
            finally
            {
                _process = null;
            }
        }

        /// <summary>Stops the running engine and the processes it started.</summary>
        public void Cancel()
        {
            try
            {
                _process?.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { /* already finished */ }
        }

        /// <summary>Command line for display / copy (quoted like Windows expects).</summary>
        public static string Describe(IEnumerable<string> args) =>
            "TiaOpennessApp " + string.Join(" ", args.Select(a => a.Length == 0 || a.Any(char.IsWhiteSpace) ? "\"" + a + "\"" : a));
    }
}
