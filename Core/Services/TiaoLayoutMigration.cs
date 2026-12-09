using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Moves data from the first TIAO layout (Hardware\&lt;P&gt;.db, Program\&lt;P&gt;\, Csv\&lt;P&gt;\ at the root)
    /// to the project-first layout (&lt;P&gt;\Hardware\, &lt;P&gt;\Program\, &lt;P&gt;\Csv\). Nothing is
    /// overwritten: an item whose target already exists is left in place and reported.
    /// </summary>
    public static class TiaoLayoutMigration
    {
        private static readonly string[] HardwareSuffixes = { ".db.bak", ".db.new", ".db", ".aml" };
        private static readonly string[] FolderSuffixes = { ".bak", ".new" };

        /// <summary>Old-layout folders present at the root (Hardware, Program, Csv with old content).</summary>
        public static List<string> FindLegacyFolders(string root)
        {
            var found = new List<string>();
            if (HardwareItems(root).Any())
                found.Add(TiaoPaths.HardwareFolderName);
            if (FolderItems(root, TiaoPaths.ProgramFolderName).Any())
                found.Add(TiaoPaths.ProgramFolderName);
            if (FolderItems(root, TiaoPaths.CsvFolderName).Any())
                found.Add(TiaoPaths.CsvFolderName);
            return found;
        }

        /// <summary>Plans (and unless <paramref name="dryRun"/>, performs) the moves.</summary>
        public static MigrationReport Migrate(string root, bool dryRun)
        {
            var report = new MigrationReport();
            var moves = new List<(string From, string To, bool IsDirectory)>();

            foreach ((string file, string project) in HardwareItems(root))
                moves.Add((file, Path.Combine(root, project, TiaoPaths.HardwareFolderName, Path.GetFileName(file)), false));

            foreach (string kind in new[] { TiaoPaths.ProgramFolderName, TiaoPaths.CsvFolderName })
                foreach ((string dir, string project, string suffix) in FolderItems(root, kind))
                    moves.Add((dir, Path.Combine(root, project, kind + suffix), true));

            foreach (var move in moves)
            {
                bool exists = move.IsDirectory ? Directory.Exists(move.To) : File.Exists(move.To);
                if (exists)
                {
                    report.Skipped.Add($"{move.From} (target exists: {move.To})");
                    continue;
                }
                report.Moved.Add($"{move.From} -> {move.To}");
                if (dryRun)
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
                if (move.IsDirectory)
                    Directory.Move(move.From, move.To);
                else
                    File.Move(move.From, move.To);
            }

            if (!dryRun)
            {
                foreach (string folder in new[] { TiaoPaths.HardwareFolderName, TiaoPaths.ProgramFolderName, TiaoPaths.CsvFolderName })
                {
                    string old = Path.Combine(root, folder);
                    if (Directory.Exists(old) && !Directory.EnumerateFileSystemEntries(old).Any())
                    {
                        Directory.Delete(old);
                        report.RemovedFolders.Add(old);
                    }
                }
            }
            return report;
        }

        // root\Hardware\<P>.db | <P>.aml | <P>.db.bak ...
        private static IEnumerable<(string File, string Project)> HardwareItems(string root)
        {
            string dir = Path.Combine(root, TiaoPaths.HardwareFolderName);
            if (!Directory.Exists(dir))
                yield break;
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                string? suffix = HardwareSuffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));
                if (suffix != null && name.Length > suffix.Length)
                    yield return (file, name.Substring(0, name.Length - suffix.Length));
            }
        }

        // root\Program\<P>[.bak|.new] and root\Csv\<P> (a project folder never contains a folder named
        // Hardware/Program/Csv at its first level with project data of its own, so these are old items).
        private static IEnumerable<(string Dir, string Project, string Suffix)> FolderItems(string root, string kind)
        {
            string dir = Path.Combine(root, kind);
            if (!Directory.Exists(dir))
                yield break;
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                string suffix = FolderSuffixes.FirstOrDefault(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                string project = name.Substring(0, name.Length - suffix.Length);
                if (project.Length > 0)
                    yield return (sub, project, suffix);
            }
        }
    }

    public sealed class MigrationReport
    {
        public List<string> Moved { get; } = new List<string>();
        public List<string> Skipped { get; } = new List<string>();
        public List<string> RemovedFolders { get; } = new List<string>();
    }
}
