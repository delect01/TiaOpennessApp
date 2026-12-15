using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TiaOpennessApp.Models;
using TiaOpennessApp.Models.Catalog;
using TiaOpennessApp.Models.Database;
using TiaOpennessApp.Models.Generation;
using TiaOpennessApp.Services;

namespace TiaOpennessApp
{
    /// <summary>
    /// TIAO data-layout commands (ROADMAP R1): hardware and catalog as .db under the TIAO data
    /// root, and .db &lt;-&gt; CSV conversions. Exit codes: 0 ok, 1 failed, 2 wrong usage.
    /// </summary>
    partial class Program
    {
        /// <summary>Runs a TIAO command; false if <paramref name="command"/> is not one of them.</summary>
        private static bool TryRunTiaoCommand(string command, string[] args)
        {
            try
            {
                bool handled = RunTiaoCommand(command, args);
                // Commands that change a hardware or program database keep every project.json in step.
                if (handled && ManifestCommands.Contains(command) && Environment.ExitCode == 0)
                {
                    foreach (string name in ProjectManifest.RefreshAll())
                        Console.WriteLine($"Project manifest updated: {name}\\{ProjectManifest.FileName}");
                }
                return handled;
            }
            catch (ArgumentException ex)
            {
                // Bad names or paths (e.g. a reserved project name): a usage error, not a crash.
                Console.WriteLine($"ERROR: {ex.Message}");
                Environment.ExitCode = 2;
                return true;
            }
        }

        /// <summary>TIAO commands that write a hardware or program database.</summary>
        private static readonly HashSet<string> ManifestCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--extract-hardware", "--csv-to-hardware", "--import-engineering",
            "--extract-program", "--csv-to-program", "--add-block-package",
        };

        private static bool RunTiaoCommand(string command, string[] args)
        {
            string[] positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            string? Option(string name) => args.Skip(1)
                .FirstOrDefault(a => a.StartsWith("--" + name + "=", StringComparison.OrdinalIgnoreCase))
                ?.Substring(name.Length + 3);
            bool Flag(string name) => args.Skip(1).Any(a => a.Equals("--" + name, StringComparison.OrdinalIgnoreCase));

            switch (command)
            {
                case "--extract-hardware":
                    if (positional.Length < 1)
                        return Usage("--extract-hardware <project.ap21> [--name=<P>] [--catalog=<catalog.db|Catalog.csv>] [--no-golden]");
                    ExtractHardware(positional[0], Option("name"), Option("catalog"), !Flag("no-golden"));
                    return true;

                case "--generate-hardware":
                    if (positional.Length < 2)
                        return Usage("--generate-hardware <P|hardware.db> <targetDirectory> [projectName] [--golden=<aml>|--no-golden]");
                    GenerateHardware(positional[0], positional[1], positional.Length >= 3 ? positional[2] : null,
                        Option("golden"), Flag("no-golden"));
                    return true;

                case "--extract-catalog":
                    if (positional.Length < 1)
                        return Usage("--extract-catalog <project.ap21> [<C>|catalog.db]   (default C = Catalog)");
                    ExtractCatalog(positional[0], positional.Length >= 2 ? positional[1] : "Catalog");
                    return true;

                case "--hardware-to-csv":
                    if (positional.Length < 1)
                        return Usage("--hardware-to-csv <P|hardware.db> [outputDir]   (default Csv\\<P>)");
                    HardwareToCsv(positional[0], positional.Length >= 2 ? positional[1] : null);
                    return true;

                case "--csv-to-hardware":
                    if (positional.Length < 2)
                        return Usage("--csv-to-hardware <csvDir> <P|hardware.db> [--catalog=<Catalog.csv>]");
                    CsvToHardware(positional[0], positional[1], Option("catalog"));
                    return true;

                case "--import-engineering":
                    if (positional.Length < 2)
                        return Usage("--import-engineering <workbook.xlsx> <P|hardware.db> [--catalog=<catalog.db|Catalog.csv>] [--reference-aml=<file.aml>] [--bundles=<file>] [--axis-start=<byte|tia>] [--safety-start=<byte|tia>] [--csv=<dir>] [--dry-run]");
                    ImportEngineering(positional[0], positional[1], Option("catalog"), Option("reference-aml"), Option("bundles"),
                        Option("axis-start"), Option("safety-start"), Option("csv"), Flag("dry-run"));
                    return true;

                case "--project-info":
                case "--network-tree":
                    if (positional.Length < 1)
                        return Usage(command + " <project.ap21>");
                    ShowOpenedProject(positional[0], command == "--network-tree");
                    return true;

                case "--new-tia-project":
                    if (positional.Length < 2)
                        return Usage("--new-tia-project <targetDirectory> <projectName>");
                    NewTiaProject(positional[0], positional[1]);
                    return true;

                case "--migrate-layout":
                    MigrateLayout(Flag("dry-run"));
                    return true;

                case "--extract-program":
                    if (positional.Length < 1)
                        return Usage("--extract-program <project.ap21> [--name=<P>] [--device=<PLC>]");
                    ExtractProgram(positional[0], Option("name"), Option("device"));
                    return true;

                case "--generate-program":
                    if (positional.Length < 3)
                        return Usage("--generate-program <P|ProgramBlocks.db> <templateProject.ap21> <targetDirectory> [projectName] [--override] [--no-compile] [--force]");
                    GenerateProgram(positional[0], positional[1], positional[2], positional.Length >= 4 ? positional[3] : null,
                        Flag("override"), !Flag("no-compile"), Flag("force"));
                    return true;

                case "--project-manifest":
                    // Rewrites project.json of one project (or of all projects) and prints what it holds.
                    if (positional.Length >= 1)
                    {
                        string name = TiaoPaths.ProjectNameFrom(positional[0]);
                        ProjectManifest.Refresh(name);
                        ProjectManifest? manifest = ProjectManifest.Read(name);
                        Console.WriteLine($"{name}\\{ProjectManifest.FileName}");
                        Console.WriteLine(manifest == null
                            ? "  (no project folder)"
                            : $"  hardware: {manifest.HardwareDb ?? "-"} ({manifest.HardwareDeviceCount} device(s), catalog {manifest.CatalogVersion ?? "-"})");
                        Console.WriteLine(manifest == null
                            ? string.Empty
                            : $"  program:  {manifest.ProgramDb ?? "-"} ({manifest.ProgramBlockCount} item(s), PLCs: {string.Join(", ", manifest.ProgramDevices)})");
                        if (manifest?.ProgramDb != null)
                        {
                            ProgramLinkCheck link = ProjectManifest.CheckProgramLink(Path.Combine(TiaoPaths.ProjectDir(name), TiaoPaths.ProgramFolderName));
                            foreach (string warning in link.Warnings)
                                Console.WriteLine($"  WARN {warning}");
                            foreach (string error in link.Errors)
                                Console.WriteLine($"  ERROR {error}");
                            Console.WriteLine(link.Ok ? "  program link: OK" : "  program link: NOT OK (--generate-program refuses unless --force)");
                        }
                    }
                    else
                    {
                        List<string> written = ProjectManifest.RefreshAll();
                        Console.WriteLine($"{TiaoPaths.ListProjects().Count} project(s); written: {(written.Count == 0 ? "none (all up to date)" : string.Join(", ", written))}");
                    }
                    return true;

                case "--program-info":
                    if (positional.Length < 1)
                        return Usage("--program-info <P|ProgramBlocks.db>");
                    ProgramInfo(positional[0]);
                    return true;

                case "--program-to-csv":
                    if (positional.Length < 1)
                        return Usage("--program-to-csv <P|ProgramBlocks.db> [outputDir]   (default Csv\\<P>)");
                    ProgramToCsv(positional[0], positional.Length >= 2 ? positional[1] : null);
                    return true;

                case "--csv-to-program":
                    if (positional.Length < 2)
                        return Usage("--csv-to-program <csvDir> <P|programFolder>");
                    CsvToProgram(positional[0], positional[1]);
                    return true;

                case "--block-deps":
                    if (positional.Length < 2)
                        return Usage("--block-deps <P|ProgramBlocks.db> <block>[,<block>...] [--device=<PLC>] [--with-db=<DB>[,<DB>...]] " +
                                     "[--with-tags=<table>[,<table>...]] [--tree]");
                    BlockDeps(positional[0], SplitList(positional[1]), Option("device"), SplitList(Option("with-db")),
                        SplitList(Option("with-tags")), Flag("tree"));
                    return true;

                case "--block-package-add":
                    if (positional.Length < 3 || Option("id") == null)
                        return Usage("--block-package-add <catalogSource.db> <P|ProgramBlocks.db> <block>[,<block>...] --id=<id> " +
                                     "[--name=\"...\"] [--version=<v>] [--description=\"...\"] [--device=<PLC>] [--with-db=<DB>[,<DB>...]] " +
                                     "[--with-tags=<table>[,<table>...]]");
                    BlockPackageAdd(positional[0], positional[1], SplitList(positional[2]), Option("id")!, Option("name"),
                        Option("version"), Option("description"), Option("device"), SplitList(Option("with-db")), SplitList(Option("with-tags")));
                    return true;

                case "--block-package-list":
                    if (positional.Length < 1)
                        return Usage("--block-package-list <catalogSource.db|approvedCatalogRoot> [--public-key=<file>] [--details]");
                    BlockPackageList(positional[0], Option("public-key"), Flag("details"));
                    return true;

                case "--catalog-set-tag-templates":
                    if (positional.Length < 2)
                        return Usage("--catalog-set-tag-templates <catalogSource.db> <templates.csv> [--types=<folder of PLC data type XML>]");
                    SetCatalogTagTemplates(positional[0], positional[1], Option("types"));
                    return true;

                case "--catalog-tag-templates":
                    if (positional.Length < 1)
                        return Usage("--catalog-tag-templates <catalogSource.db|catalog.db> [--csv=<out.csv>]");
                    ListCatalogTagTemplates(positional[0], Option("csv"));
                    return true;

                case "--catalog-delete-tag-templates":
                    if (positional.Length < 2)
                        return Usage("--catalog-delete-tag-templates <catalogSource.db> <typeKey>");
                    DeleteCatalogTagTemplates(positional[0], positional[1]);
                    return true;

                case "--kit-set-packages":
                    if (positional.Length < 3)
                        return Usage("--kit-set-packages <catalogSource.db|C> <kitId> <packageId>[,<packageId>...] | none");
                    SetKitPackages(positional[0], positional[1], positional[2]);
                    return true;

                case "--catalog-set-gsd-aml":
                    if (positional.Length < 2)
                        return Usage("--catalog-set-gsd-aml <catalogSource.db> <P|export.aml>");
                    SetCatalogGsdAml(positional[0], positional[1]);
                    return true;

                case "--block-package-delete":
                    if (positional.Length < 2)
                        return Usage("--block-package-delete <catalogSource.db> <id>");
                    if (BlockPackageService.Delete(positional[0], positional[1]))
                    {
                        Console.WriteLine($"Block package '{positional[1]}' deleted from {Path.GetFullPath(positional[0])}.");
                        Environment.ExitCode = 0;
                    }
                    else
                    {
                        Console.WriteLine($"ERROR: no block package '{positional[1]}' in {Path.GetFullPath(positional[0])}.");
                        Environment.ExitCode = 1;
                    }
                    return true;

                case "--add-block-package":
                    if (positional.Length < 2)
                        return Usage("--add-block-package <P|ProgramBlocks.db> <packageId> [--catalog=<approvedCatalogRoot>] [--device=<PLC>] " +
                                     "[--group=<folder>] [--replace] [--dry-run] [--public-key=<file>]");
                    AddBlockPackage(positional[0], positional[1], Option("catalog"), Option("device"), Option("group"),
                        Flag("replace"), Flag("dry-run"), Option("public-key"));
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>Shown when the exe runs without arguments (the console menu was replaced by TIAO.exe).</summary>
        private static void PrintCliHelp()
        {
            Console.WriteLine("TiaOpennessApp - TIA Portal Openness V21 engine and command line of TIAO Engineering.");
            Console.WriteLine("The user interface is TIAO.exe. Every command is described in CLI.md.");
            Console.WriteLine();
            Console.WriteLine("Data (TIAO data root):");
            Console.WriteLine("  --paths [--create]                 --set-data-root <dir>|--default");
            Console.WriteLine("  --set-approved-catalog <dir>       --migrate-layout [--dry-run]");
            Console.WriteLine("Hardware:");
            Console.WriteLine("  --extract-hardware <project.ap21> [--name=<P>] [--catalog=<db|csv>] [--no-golden]");
            Console.WriteLine("  --generate-hardware <P|db> <targetDir> [name] [--golden=<aml>|--no-golden]");
            Console.WriteLine("  --hardware-to-csv <P|db> [dir]     --csv-to-hardware <dir> <P|db>");
            Console.WriteLine("  --import-engineering <workbook.xlsx> <P|db> [--catalog=..] [--reference-aml=..] [--bundles=..]");
            Console.WriteLine("                       [--axis-start=<byte|tia>] [--safety-start=<byte|tia>] [--csv=<dir>] [--dry-run]");
            Console.WriteLine("Program:");
            Console.WriteLine("  --extract-program <project.ap21> [--name=<P>] [--device=<PLC>]");
            Console.WriteLine("  --generate-program <P> <template.ap21> <targetDir> [name] [--override] [--no-compile] [--force]");
            Console.WriteLine("  --program-info <P>   --program-to-csv <P> [dir]   --csv-to-program <dir> <P>");
            Console.WriteLine("  --block-deps <P> <block>[,<block>...] [--device=<PLC>] [--with-db=<DB>,...] [--with-tags=<table>,...] [--tree]");
            Console.WriteLine("Catalog:");
            Console.WriteLine("  --extract-catalog <project.ap21> [<C>|db]   --catalog-publish   --catalog-verify   --kit-list ...");
            Console.WriteLine("  --catalog-set-gsd-aml <source.db> <P|export.aml>   (GSD devices for projects without a golden AML)");
            Console.WriteLine("  --catalog-set-tag-templates <source.db> <templates.csv> [--types=<XML folder>]   (I/O tags per module type)");
            Console.WriteLine("  --catalog-tag-templates <source.db|catalog.db> [--csv=<out.csv>]   --catalog-delete-tag-templates <source.db> <typeKey>");
            Console.WriteLine("  --block-package-add <source.db> <P> <block>[,...] --id=<id> [--with-db=...] [--with-tags=...]   --block-package-list <source.db|catalog>");
            Console.WriteLine("  --block-package-delete <source.db> <id>");
            Console.WriteLine("  --add-block-package <P> <packageId> [--catalog=<root>] [--device=<PLC>] [--group=<folder>] [--replace] [--dry-run]");
            Console.WriteLine("Projects in TIA:");
            Console.WriteLine("  --project-info <project.ap21>      --network-tree <project.ap21>");
            Console.WriteLine("  --new-tia-project <dir> <name>     --generate-project-db <db> <approvedCatalog> <dir> <name> [aml]");
            Console.WriteLine("Openness access:");
            Console.WriteLine("  --check-allowlist   --fix-allowlist   --remove-allowlist");
            Console.WriteLine();
            Console.WriteLine("Exit codes of the TIAO commands: 0 ok, 1 failed, 2 wrong usage.");
        }

        private static bool Usage(string text)
        {
            Console.WriteLine("Usage: TiaOpennessApp " + text);
            Environment.ExitCode = 2;
            return true;
        }

        // ------------------------------------------------------------------ TIA -> Hardware\<P>.db

        private static void ExtractHardware(string projectPath, string? name, string? baseCatalog, bool exportGolden)
        {
            string projectName = TiaoPaths.ProjectNameFrom(name ?? projectPath);
            string hardwareDb = TiaoPaths.HardwareDb(projectName);

            // The base catalog is read before TIA is opened, so a wrong file fails at once.
            List<CatalogEntry> baseTypes;
            try
            {
                baseTypes = baseCatalog == null ? new List<CatalogEntry>() : HardwareDbService.LoadCatalogTypes(baseCatalog);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                Console.WriteLine($"ERROR: base catalog: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }
            if (baseCatalog != null)
                Console.WriteLine($"Base catalog: {Path.GetFullPath(baseCatalog)} ({baseTypes.Count} types)");

            string workDir = Path.Combine(Path.GetTempPath(), "tiao_hw_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workDir);
            try
            {
                List<NetworkDeviceInfo> devices;
                List<IoTagSpec> tags;
                List<ModuleAddressSpec> addresses;
                string? goldenNote = null;

                using (var connection = new TiaConnection())
                {
                    connection.ConnectHeadless();
                    Console.WriteLine("Connected to TIA Portal (headless).");
                    connection.OpenProject(projectPath);
                    Console.WriteLine($"Project: {connection.Project.Name}");

                    Console.WriteLine("Reading devices, modules and networks...");
                    devices = new DevicesAndNetworksService(connection.Project).ExportNetworkDevices();
                    Console.WriteLine("Reading I/O tags and I/Q addresses...");
                    var tagsService = new TagsExportService(connection.Project);
                    tags = tagsService.ExportIoTags();
                    addresses = tagsService.ExportModuleAddresses();

                    if (exportGolden)
                    {
                        string golden = TiaoPaths.HardwareGoldenAml(projectName);
                        Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
                        Console.WriteLine("Exporting the CAx golden (used to recreate GSD devices)...");
                        try
                        {
                            bool ok = CaxTransferService.ExportProject(connection.Project, new FileInfo(golden),
                                new FileInfo(Path.Combine(workDir, "golden.log")));
                            goldenNote = File.Exists(golden) && new FileInfo(golden).Length > 0
                                ? $"{golden}{(ok ? string.Empty : " (TIA reported warnings)")}"
                                : $"NOT created (TIA log: {golden}.log); the approved catalog's GSD devices will be used";
                            if (!File.Exists(golden) || new FileInfo(golden).Length == 0)
                            {
                                // An empty file would pass for a golden; keep TIA's log instead (the work folder is deleted).
                                if (File.Exists(golden))
                                    File.Delete(golden);
                                string log = Path.Combine(workDir, "golden.log");
                                if (File.Exists(log))
                                    File.Copy(log, golden + ".log", overwrite: true);
                            }
                        }
                        catch (Exception ex)
                        {
                            goldenNote = "NOT created: " + ex.Message;
                        }
                    }
                }

                // Types: those of the given catalog first (keeps its type keys), then any new ones found.
                List<CatalogEntry> catalog = baseTypes;
                List<CatalogEntry> candidates = CatalogService.GenerateCandidates(devices);
                catalog = CatalogService.Merge(catalog, candidates);

                Console.WriteLine("Writing the hardware database...");
                DocsExportReport docs = new DocsExportService(workDir, catalog).Export(devices, tags, addresses, null);
                string catalogCsv = Path.Combine(workDir, HardwareDbService.CatalogCsvFileName);
                CatalogService.Save(catalogCsv, catalog);
                DbImportResult import = HardwareDbService.FromCsv(workDir, hardwareDb, catalogCsv, Path.GetFullPath(projectPath));

                Console.WriteLine();
                Console.WriteLine($"Hardware database: {import.DbPath}");
                foreach (DbTableCount count in import.TableCounts)
                    Console.WriteLine($"  {count.TableName,-20} {count.Count,8}");
                if (goldenNote != null)
                    Console.WriteLine($"Golden AML:        {goldenNote}");
                foreach (string missing in docs.TypeKeysMissing)
                    Console.WriteLine($"  WARN: type not resolved in the catalog: {missing}");
                foreach (string warning in import.Warnings)
                    Console.WriteLine($"  WARN: {warning}");
                foreach (string error in import.Errors)
                    Console.WriteLine($"  ERROR: {error}");
                Console.WriteLine(import.Success ? "Hardware extracted." : "Hardware NOT extracted.");
                Environment.ExitCode = import.Success ? 0 : 1;
            }
            finally
            {
                TryDeleteDirectory(workDir);
            }
        }

        // ------------------------------------------------------------------ Hardware\<P>.db -> TIA

        private static void GenerateHardware(string projectOrDb, string targetDirectory, string? projectName,
            string? golden, bool noGolden)
        {
            string hardwareDb = HardwareDbService.ResolveHardwareDb(projectOrDb);
            string sourceName = HardwareDbService.ProjectNameOf(hardwareDb);
            string newName = projectName ?? sourceName;
            Console.WriteLine($"Hardware database: {hardwareDb}");
            if (!File.Exists(hardwareDb))
            {
                Console.WriteLine("ERROR: hardware database not found.");
                Environment.ExitCode = 1;
                return;
            }

            var reader = new DbGenerationReader(hardwareDb);
            GenerationParseResult parse = reader.Read();
            PrintIssues(parse.Issues);
            if (parse.HasErrors)
            {
                Console.WriteLine("Aborted: the hardware database cannot be read.");
                Environment.ExitCode = 1;
                return;
            }
            GenerationDocument doc = parse.Document;
            Console.WriteLine($"  {doc.Devices.Count} devices, {doc.Modules.Count} modules, {doc.Subnets.Count} subnets, " +
                              $"{doc.Interfaces.Count} interfaces, {doc.ModuleAddresses.Count} addresses, {doc.IoTags.Count} I/O tags");

            string? goldenAml = null;
            if (!noGolden)
            {
                goldenAml = golden ?? TiaoPaths.HardwareGoldenAml(sourceName);
                if (!File.Exists(goldenAml) || new FileInfo(goldenAml).Length == 0)
                {
                    if (golden != null)
                    {
                        Console.WriteLine($"ERROR: golden AML not found or empty: {golden}");
                        Environment.ExitCode = 1;
                        return;
                    }
                    string? catalogGsd = ApprovedCatalogGsdAml();
                    if (catalogGsd != null)
                    {
                        Console.WriteLine($"(no golden AML at {goldenAml}: GSD devices from the approved catalog, {catalogGsd})");
                        goldenAml = catalogGsd;
                    }
                    else
                    {
                        Console.WriteLine($"(no golden AML at {goldenAml} and the approved catalog has no GSD devices AML: GSD devices will not be created)");
                        goldenAml = null;
                    }
                }
                else
                {
                    Console.WriteLine($"Golden AML: {goldenAml}");
                }
            }

            using var connection = new TiaConnection();
            connection.ConnectHeadless();
            Console.WriteLine("Connected to TIA Portal (headless).");
            GenerationRunResult? run = RunFullGenerationPipeline(connection, parse, reader.ProjectCatalog,
                Path.GetDirectoryName(hardwareDb)!, targetDirectory, newName, goldenAml);
            Environment.ExitCode = run == null ? 1 : 0;
        }

        /// <summary>
        /// Puts the GSD devices of a CAx export (a project's Hardware\&lt;P&gt;.aml or any .aml) into the catalog
        /// source, as gsd\gsd-devices.aml; published with the catalog.
        /// </summary>
        private static void SetCatalogTagTemplates(string sourceDb, string templatesCsv, string? typesFolder)
        {
            Environment.ExitCode = 1;
            if (!File.Exists(sourceDb) || !File.Exists(templatesCsv))
            {
                Console.WriteLine($"ERROR: not found: {(File.Exists(sourceDb) ? Path.GetFullPath(templatesCsv) : Path.GetFullPath(sourceDb))}");
                return;
            }
            var errors = new List<string>();
            List<TiaOpennessApp.Models.Catalog.TagTemplate> templates = TagTemplateCsv.Read(templatesCsv, errors);
            List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> available = new List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition>();
            if (!string.IsNullOrWhiteSpace(typesFolder))
            {
                if (!Directory.Exists(typesFolder))
                {
                    Console.WriteLine($"ERROR: PLC data types folder not found: {Path.GetFullPath(typesFolder!)}");
                    return;
                }
                available = PlcTypeFiles.ReadFolderForCatalog(typesFolder!);
            }
            foreach (string error in errors)
                Console.WriteLine("ERROR: " + error);
            if (errors.Count > 0)
                return;

            // Only the PLC data types the templates use (and the types those use) go into the catalog.
            var used = templates.Select(t => t.PlcTypeName).Where(n => n != null).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase);
            List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> plcTypes = PlcTypeFiles.Closure(used, available, out _);
            try
            {
                using (var db = CatalogDatabase.Open(sourceDb))
                    CatalogDatabase.SaveTagTemplates(db, templates, plcTypes);
            }
            catch (InvalidDataException ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return;
            }
            Console.WriteLine($"Catalog source: {Path.GetFullPath(sourceDb)}");
            foreach (var type in templates.GroupBy(t => t.TypeKey, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"  {type.Key}: {string.Join(", ", type.Select(t => $"{t.Name} {t.DataType} {t.IoType}+{t.ByteOffset}" + (t.BitOffset > 0 ? "." + t.BitOffset : string.Empty)))}");
            foreach (var p in plcTypes)
                Console.WriteLine($"  PLC data type \"{p.Name}\"  ({(p.GroupPath.Length == 0 ? "root" : p.GroupPath)})");
            Console.WriteLine("Publish the catalog to make the templates available to the projects.");
            Environment.ExitCode = 0;
        }

        private static void ListCatalogTagTemplates(string catalogDb, string? csv)
        {
            var (templates, plcTypes) = HardwareDbService.LoadCatalogTagTemplates(Path.GetFullPath(catalogDb));
            foreach (var type in templates.GroupBy(t => t.TypeKey, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine(type.Key);
                foreach (var t in type)
                    Console.WriteLine($"  {t.Name,-24} {t.IoType}+{t.ByteOffset}{(t.BitOffset > 0 ? "." + t.BitOffset : string.Empty),-4} {t.DataType,-24} {(t.TagTable.Length == 0 ? "{DEVICE}" : t.TagTable)}");
            }
            Console.WriteLine($"{templates.Count} template(s); PLC data types: {(plcTypes.Count == 0 ? "none" : string.Join(", ", plcTypes.Select(p => "\"" + p.Name + "\"")))}");
            if (!string.IsNullOrWhiteSpace(csv))
            {
                TagTemplateCsv.Write(csv!, templates);
                Console.WriteLine($"Written: {Path.GetFullPath(csv!)}");
            }
        }

        /// <summary>Sets the block packages a kit brings (B4.1). "none" clears them. Validated on save.</summary>
        private static void SetKitPackages(string catalogOrDb, string kitId, string packages)
        {
            string sourceDb = HardwareDbService.ResolveCatalogDb(catalogOrDb);
            using (var db = CatalogDatabase.Open(sourceDb))
            {
                KitDefinition? kit = CatalogDatabase.LoadKits(db).FirstOrDefault(k => string.Equals(k.Id, kitId, StringComparison.OrdinalIgnoreCase));
                if (kit == null)
                    throw new ArgumentException($"Kit '{kitId}' is not in {sourceDb}.");

                kit.BlockPackageIds = string.Equals(packages, "none", StringComparison.OrdinalIgnoreCase)
                    ? new List<string>()
                    : packages.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
                CatalogDatabase.SaveKit(db, kit);
                Console.WriteLine(kit.BlockPackageIds.Count == 0
                    ? $"Kit {kitId}: no block packages."
                    : $"Kit {kitId}: block packages {string.Join(", ", kit.BlockPackageIds)}.");
            }
        }

        private static void DeleteCatalogTagTemplates(string sourceDb, string typeKey)
        {
            using (var db = CatalogDatabase.Open(sourceDb))
                Console.WriteLine($"{CatalogDatabase.DeleteTagTemplates(db, typeKey)} template(s) of {typeKey} deleted.");
        }

        private static void SetCatalogGsdAml(string sourceDb, string projectOrAml)
        {
            if (!File.Exists(sourceDb))
            {
                Console.WriteLine($"ERROR: catalog source not found: {Path.GetFullPath(sourceDb)}");
                Environment.ExitCode = 1;
                return;
            }
            string aml = projectOrAml.EndsWith(".aml", StringComparison.OrdinalIgnoreCase)
                ? projectOrAml
                : TiaoPaths.HardwareGoldenAml(projectOrAml);
            if (!File.Exists(aml) || new FileInfo(aml).Length == 0)
            {
                Console.WriteLine($"ERROR: no CAx export at {Path.GetFullPath(aml)} (extract the hardware with the golden, or give an .aml).");
                Environment.ExitCode = 1;
                return;
            }
            using (CatalogDatabase.Open(sourceDb)) { } // a catalog source, not another database

            string target = GsdAmlLibrary.SourcePath(sourceDb);
            List<GsdAmlDevice> devices = GsdAmlLibrary.Build(aml, target);
            Console.WriteLine($"GSD devices AML: {target}  (from {Path.GetFullPath(aml)})");
            PrintGsdTypes(devices);
            Console.WriteLine("Publish the catalog to make it available to the projects.");
            Environment.ExitCode = 0;
        }

        private static void PrintGsdTypes(List<GsdAmlDevice> devices)
        {
            foreach (IGrouping<string, GsdAmlDevice> type in devices.GroupBy(d => d.Identifier, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"  {type.Key}   ({string.Join(", ", type.Select(d => d.SourceName))})");
            Console.WriteLine($"{devices.Count} device(s), {devices.Select(d => d.Identifier).Distinct(StringComparer.OrdinalIgnoreCase).Count()} GSD type(s).");
        }

        /// <summary>GSD devices AML of the approved catalog of the settings (signature checked), or null.</summary>
        private static string? ApprovedCatalogGsdAml()
        {
            string? root = TiaoSettings.Load().ApprovedCatalogRoot;
            if (string.IsNullOrWhiteSpace(root))
                return null;
            try
            {
                return GsdAmlLibrary.PackagePath(ApprovedCatalog.Load(root!).PackageDir);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"(approved catalog not usable for GSD devices: {ex.Message})");
                return null;
            }
        }

        // ------------------------------------------------------------------ TIA -> Catalog\<C>.db

        private static void ExtractCatalog(string projectPath, string catalogOrDb)
        {
            string catalogDb = HardwareDbService.ResolveCatalogDb(catalogOrDb);
            List<NetworkDeviceInfo> devices;
            using (var connection = new TiaConnection())
            {
                connection.ConnectHeadless();
                Console.WriteLine("Connected to TIA Portal (headless).");
                connection.OpenProject(projectPath);
                Console.WriteLine($"Project: {connection.Project.Name}");
                Console.WriteLine("Scanning devices and modules...");
                devices = new DevicesAndNetworksService(connection.Project).ExportNetworkDevices();
            }

            CatalogMergeResult merge = HardwareDbService.MergeIntoCatalogDb(catalogDb, CatalogService.GenerateCandidates(devices));
            Console.WriteLine();
            Console.WriteLine($"Catalog database: {merge.CatalogDb}");
            Console.WriteLine($"  types before {merge.Existing}, candidates {merge.Candidates}, added {merge.Added.Count}, kits {merge.Kits}");
            foreach (string added in merge.Added)
                Console.WriteLine($"  + {added}");
            foreach (string skipped in merge.Skipped)
                Console.WriteLine($"  WARN: not added, type key already used with another TIA version: {skipped}");
            Environment.ExitCode = 0;
        }

        // ------------------------------------------------------------------ .db <-> CSV

        private static void HardwareToCsv(string projectOrDb, string? outputDir)
        {
            string hardwareDb = HardwareDbService.ResolveHardwareDb(projectOrDb);
            string output = outputDir ?? TiaoPaths.CsvProjectDir(HardwareDbService.ProjectNameOf(hardwareDb));
            DbExportResult result = HardwareDbService.ToCsv(hardwareDb, output);

            Console.WriteLine($"Hardware database: {result.DbPath}");
            Console.WriteLine($"CSV folder:        {result.OutputDir}");
            foreach (DbFileCount count in result.FileCounts)
                Console.WriteLine($"  {Path.GetFileName(count.FileName),-22} {count.Count,8}");
            foreach (string error in result.Errors)
                Console.WriteLine($"  ERROR: {error}");
            Console.WriteLine(result.Success ? "CSV written." : "CSV NOT written.");
            Environment.ExitCode = result.Success ? 0 : 1;
        }

        private static void CsvToHardware(string csvDir, string projectOrDb, string? catalogCsv)
        {
            string hardwareDb = HardwareDbService.ResolveHardwareDb(projectOrDb);
            DbImportResult result = HardwareDbService.FromCsv(csvDir, hardwareDb, catalogCsv, Path.GetFullPath(csvDir));

            Console.WriteLine($"CSV folder:        {Path.GetFullPath(csvDir)}");
            Console.WriteLine($"Hardware database: {result.DbPath}");
            foreach (DbTableCount count in result.TableCounts)
                Console.WriteLine($"  {count.TableName,-20} {count.Count,8}");
            foreach (string warning in result.Warnings)
                Console.WriteLine($"  WARN: {warning}");
            foreach (string error in result.Errors)
                Console.WriteLine($"  ERROR: {error}");
            Console.WriteLine(result.Success ? "Hardware database written." : "Hardware database NOT written (the existing one is unchanged).");
            Environment.ExitCode = result.Success ? 0 : 1;
        }

        // ------------------------------------------------------------------ engineering workbook -> hardware .db

        /// <summary>
        /// Reads the electrical-engineering workbook, reports every inconsistency (sheet!row) and, when
        /// it has no errors, writes the CSV documents and builds the project's hardware database.
        /// </summary>
        /// <summary>"--x=850" → 850, "--x=tia" → null (TIA assigns), absent → the default.</summary>
        private static bool TryAddressStart(string? text, int? fallback, string option, out int? value)
        {
            value = fallback;
            if (string.IsNullOrWhiteSpace(text))
                return true;
            if (text!.Trim().Equals("tia", StringComparison.OrdinalIgnoreCase))
            {
                value = null;
                return true;
            }
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0)
            {
                value = n;
                return true;
            }
            Console.WriteLine($"ERROR: --{option}={text}: expected a byte number or 'tia'.");
            return false;
        }

        private static void ImportEngineering(string workbook, string projectOrDb, string? catalogPath, string? referenceAml, string? bundlesPath,
            string? axisStart, string? safetyStart, string? csvDir, bool dryRun)
        {
            Environment.ExitCode = 1;
            List<CatalogEntry> types;
            string catalogSource;
            List<TiaOpennessApp.Models.Catalog.TagTemplate> tagTemplates;
            List<TiaOpennessApp.Models.Catalog.PlcTypeDefinition> plcTypes;
            List<TiaOpennessApp.Models.Catalog.KitDefinition> kits;
            if (!string.IsNullOrWhiteSpace(catalogPath))
            {
                catalogSource = Path.GetFullPath(catalogPath);
                try
                {
                    types = HardwareDbService.LoadCatalogTypes(catalogSource);
                    (tagTemplates, plcTypes) = HardwareDbService.LoadCatalogTagTemplates(catalogSource);
                    kits = HardwareDbService.LoadCatalogKits(catalogSource);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
                {
                    Console.WriteLine($"ERROR: catalog: {ex.Message}");
                    return;
                }
            }
            else
            {
                string? root = TiaoSettings.Load().ApprovedCatalogRoot;
                if (string.IsNullOrWhiteSpace(root))
                {
                    Console.WriteLine("ERROR: no catalog: pass --catalog=<catalog.db|Catalog.csv> or configure the approved catalog.");
                    return;
                }
                ApprovedCatalog approved = ApprovedCatalog.Load(root!);
                catalogSource = approved.PackageDir;
                types = approved.Types;
                tagTemplates = approved.TagTemplates;
                plcTypes = approved.PlcTypes;
                kits = approved.Kits;
                referenceAml ??= GsdAmlLibrary.PackagePath(approved.PackageDir);
            }

            var options = new EngineeringExcelReader.Options { Catalog = types, TagTemplates = tagTemplates, PlcTypes = plcTypes, Kits = kits };

            // GSD library: the one generation copies GSD devices from (approved catalog), else the catalog source's.
            string? gsdLibrary = ApprovedCatalogGsdAml();
            if (gsdLibrary == null && catalogSource.EndsWith(TiaoPaths.DbExtension, StringComparison.OrdinalIgnoreCase)
                && File.Exists(GsdAmlLibrary.SourcePath(catalogSource)))
                gsdLibrary = GsdAmlLibrary.SourcePath(catalogSource);
            if (gsdLibrary != null)
            {
                try
                {
                    options.GsdDevices = GsdAmlLibrary.Read(gsdLibrary);
                    Console.WriteLine($"GSD library: {options.GsdDevices.Count} device(s) ({gsdLibrary})");
                }
                catch (Exception ex) when (ex is IOException || ex is System.Xml.XmlException)
                {
                    Console.WriteLine($"(GSD library not readable: {ex.Message})");
                }
            }
            if (tagTemplates.Count > 0)
                Console.WriteLine($"Tag templates: {tagTemplates.Count} for {tagTemplates.Select(t => t.TypeKey).Distinct(StringComparer.OrdinalIgnoreCase).Count()} module type(s), "
                    + $"{plcTypes.Count} PLC data type(s)");
            if (!string.IsNullOrWhiteSpace(bundlesPath))
                EngineeringExcelReader.LoadBundles(bundlesPath!, options.Bundles);
            foreach (var b in options.Bundles)
                Console.WriteLine($"Bundle: {b.Key} = {string.Join(" + ", b.Value)}");
            if (!TryAddressStart(axisStart, options.AxisAddressStart, "axis-start", out int? axisFirst)
                || !TryAddressStart(safetyStart, options.SafetyAddressStart, "safety-start", out int? safetyFirst))
                return;
            options.AxisAddressStart = axisFirst;
            options.SafetyAddressStart = safetyFirst;
            Console.WriteLine($"Axis addresses: process data from {(axisFirst?.ToString(CultureInfo.InvariantCulture) ?? "TIA")}, "
                + $"safety modules from {(safetyFirst?.ToString(CultureInfo.InvariantCulture) ?? "TIA")}");
            if (!string.IsNullOrWhiteSpace(referenceAml))
            {
                options.Controllers = MoviCControllerProfiles.FromAml(referenceAml!);
                options.ModuleSizes = MoviCControllerProfiles.ModuleSizesFromAml(referenceAml!);
                Console.WriteLine($"Reference AML: {Path.GetFullPath(referenceAml!)} ({options.ModuleSizes.Count} module types with I/O sizes)");
                foreach (MoviCControllerProfile p in options.Controllers.Values)
                    Console.WriteLine($"Reference MOVI-C: {p.HeadIdentifier.Substring(p.HeadIdentifier.LastIndexOf('/') + 1)}: "
                        + $"safety slots 1-{p.SafetySlots}, process data from slot {p.FirstPdSlot} ({string.Format(CultureInfo.InvariantCulture, p.PdPattern, "n")})");
            }

            Console.WriteLine($"Workbook: {Path.GetFullPath(workbook)}");
            Console.WriteLine($"Catalog:  {catalogSource} ({types.Count} types)");
            EngineeringExcelReader.Result read = EngineeringExcelReader.Read(workbook, options);
            GenerationDocument doc = read.Document;

            Console.WriteLine($"PLC: {read.PlcName}");
            foreach (string info in read.Info)
                Console.WriteLine("  " + info);
            Console.WriteLine($"Devices {doc.Devices.Count}, modules {doc.Modules.Count}, interfaces {doc.Interfaces.Count}, "
                + $"addresses {doc.ModuleAddresses.Count}, tags {doc.IoTags.Count}");
            foreach (CatalogEntry created in read.NewTypes)
                Console.WriteLine($"  NEW TYPE (not in the catalog yet): {created.TypeKey}  {created.Identifier}");

            foreach (ParseIssue issue in read.Issues.OrderByDescending(i => i.Level).ThenBy(i => i.Source).ThenBy(i => i.Row))
                Console.WriteLine($"  {(issue.Level == ParseIssueLevel.Error ? "ERROR" : "WARN ")} {issue.Source}!{ColumnLetter(issue.Column)}{issue.Row}: {issue.Message}");
            Console.WriteLine($"{read.Errors} error(s), {read.Warnings} warning(s).");

            if (dryRun)
            {
                Console.WriteLine("Dry run: nothing written.");
                Environment.ExitCode = read.Errors == 0 ? 0 : 1;
                return;
            }
            if (read.Errors > 0)
            {
                Console.WriteLine("Hardware database NOT written: fix the errors in the workbook first.");
                return;
            }

            string hardwareDb = HardwareDbService.ResolveHardwareDb(projectOrDb);
            string folder = csvDir != null
                ? Path.GetFullPath(csvDir)
                : Path.Combine(Path.GetDirectoryName(hardwareDb)!, Path.GetFileNameWithoutExtension(hardwareDb) + "_engineering_csv");
            Directory.CreateDirectory(folder);
            new CsvGenerationWriter(folder).Write(doc);
            var catalogCsv = read.UsedTypes.Concat(read.NewTypes).GroupBy(t => t.TypeKey, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            CatalogService.Save(Path.Combine(folder, HardwareDbService.CatalogCsvFileName), catalogCsv);
            Console.WriteLine($"CSV documents: {folder}");

            DbImportResult result = HardwareDbService.FromCsv(folder, hardwareDb, null, Path.GetFullPath(workbook));
            Console.WriteLine($"Hardware database: {result.DbPath}");
            foreach (DbTableCount count in result.TableCounts)
                Console.WriteLine($"  {count.TableName,-20} {count.Count,8}");
            foreach (string warning in result.Warnings)
                Console.WriteLine($"  WARN: {warning}");
            foreach (string error in result.Errors)
                Console.WriteLine($"  ERROR: {error}");
            Console.WriteLine(result.Success ? "Hardware database written." : "Hardware database NOT written (the existing one is unchanged).");
            Environment.ExitCode = result.Success ? 0 : 1;
        }

        private static string ColumnLetter(int column)
        {
            if (column <= 0)
                return string.Empty;
            string letters = string.Empty;
            while (column > 0)
            {
                int rem = (column - 1) % 26;
                letters = (char)('A' + rem) + letters;
                column = (column - 1) / 26;
            }
            return letters;
        }

        // ------------------------------------------------------------------ project info (was the console menu)

        private static void ShowOpenedProject(string projectPath, bool networkTree)
        {
            using var connection = new TiaConnection();
            connection.ConnectHeadless();
            connection.OpenProject(projectPath);
            if (networkTree)
            {
                Console.WriteLine("═══ NETWORK DEVICES TREE ═══\n");
                new DevicesAndNetworksService(connection).PrintNetworkTree();
            }
            else
            {
                Console.WriteLine("═══ PROJECT INFO ═══");
                new ProjectService(connection).PrintProjectInfo();
            }
            Environment.ExitCode = 0;
        }

        private static void NewTiaProject(string targetDirectory, string projectName)
        {
            using var connection = new TiaConnection();
            connection.ConnectHeadless();
            Console.WriteLine("Creating the TIA project (ProjectComposition.Create)...");
            var created = new ProjectCreationService(connection).CreateNewProject(targetDirectory, projectName);
            Console.WriteLine($"Created project: {created.Path.FullName}");
            Console.WriteLine($"  Name:       {created.Name}");
            Console.WriteLine($"  Version:    {created.Version}");
            created.Close();
            Environment.ExitCode = 0;
        }

        // ------------------------------------------------------------------ layout migration

        private static void MigrateLayout(bool dryRun)
        {
            string root = TiaoPaths.Root;
            Console.WriteLine($"Data root: {root}{(dryRun ? "  (dry run: nothing is moved)" : string.Empty)}");
            MigrationReport report = TiaoLayoutMigration.Migrate(root, dryRun);
            foreach (string moved in report.Moved)
                Console.WriteLine($"  {(dryRun ? "WOULD MOVE" : "MOVED")} {moved}");
            foreach (string skipped in report.Skipped)
                Console.WriteLine($"  SKIPPED {skipped}");
            foreach (string removed in report.RemovedFolders)
                Console.WriteLine($"  REMOVED empty {removed}");
            Console.WriteLine(report.Moved.Count == 0 && report.Skipped.Count == 0
                ? "Nothing to migrate."
                : $"{report.Moved.Count} item(s) {(dryRun ? "to move" : "moved")}, {report.Skipped.Count} skipped.");
            Environment.ExitCode = report.Skipped.Count == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ TIA -> <P>\Program

        private static void ExtractProgram(string projectPath, string? name, string? deviceFilter)
        {
            string projectName = TiaoPaths.ProjectNameFrom(name ?? projectPath);
            string programDir = TiaoPaths.ProgramProjectDir(projectName);

            using var connection = new TiaConnection();
            connection.ConnectHeadless();
            Console.WriteLine("Connected to TIA Portal (headless).");
            connection.OpenProject(projectPath);
            Console.WriteLine($"Project: {connection.Project.Name}");
            Console.WriteLine("Exporting program blocks, PLC data types and tag tables...");

            BlockDocsExportReport? report = null;
            ProgramDbSummary summary = ProgramDbService.ReplaceProgramDir(programDir, building =>
            {
                report = new BlocksExportService(connection.Project).ExportDocs(building, deviceFilter);
                return report.Blocks;
            }, source: Path.GetFullPath(projectPath), projectName: projectName);

            Console.WriteLine();
            PrintProgramSummary(summary);
            foreach (string error in report!.Errors)
                Console.WriteLine($"  BLOCK WARN: {error}");
            Console.WriteLine($"Exported {report.Exported}, skipped {report.Skipped} (know-how protected), warnings {report.Errors.Count}.");
            Environment.ExitCode = summary.MissingFiles.Count == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ Program\<P> -> TIA

        private static void GenerateProgram(string projectOrPath, string templatePath, string targetDirectory,
            string? projectName, bool overrideExisting, bool compile, bool force)
        {
            if (!TryReadProgram(projectOrPath, out ProgramDbContent content))
                return;
            string programDir = content.ProgramDir;
            Console.WriteLine($"Program database: {content.DbPath} ({content.Blocks.Count} item(s))");

            // The program must belong to the hardware of its own project (project.json / same folder).
            ProgramLinkCheck link = ProjectManifest.CheckProgramLink(programDir);
            foreach (string warning in link.Warnings)
                Console.WriteLine($"  WARN {warning}");
            foreach (string error in link.Errors)
                Console.WriteLine($"  {(force ? "WARN " : "ERROR")} {error}");
            if (!link.Ok && !force)
            {
                Console.WriteLine("Aborted: the program's PLCs are not in the project's hardware (use --force to generate anyway).");
                Environment.ExitCode = 1;
                return;
            }

            ProgramCheck check = ProgramDbService.Check(content);
            foreach (string missing in check.Missing)
                Console.WriteLine($"  ERROR missing XML: {missing}");
            foreach (string changed in check.Changed)
                Console.WriteLine($"  {(force ? "WARN " : "ERROR")} XML changed since extraction: {changed}");
            if (check.Missing.Count > 0 || (check.Changed.Count > 0 && !force))
            {
                Console.WriteLine(check.Missing.Count > 0
                    ? "Aborted: XML files are missing."
                    : "Aborted: XML files were changed after extraction (use --force to generate anyway).");
                Environment.ExitCode = 1;
                return;
            }

            var parse = new GenerationParseResult();
            parse.Document.Blocks = content.Blocks;
            string name = projectName ?? TiaoPaths.ProjectNameOfPath(programDir) + "_program";

            using var connection = new TiaConnection();
            bool ok = RunBlocksGeneration(connection, templatePath, parse, programDir, targetDirectory, name,
                overrideExisting, compile, new List<CatalogEntry>());
            Environment.ExitCode = ok ? 0 : 1;
        }

        // ------------------------------------------------------------------ info / CSV

        private static void ProgramInfo(string projectOrPath)
        {
            if (!TryReadProgram(projectOrPath, out ProgramDbContent content))
                return;
            Console.WriteLine($"Program database: {content.DbPath}");
            foreach (KeyValuePair<string, string> info in content.Info)
                Console.WriteLine($"  {info.Key,-14} {info.Value}");
            foreach (IGrouping<string, BlockSpec> device in content.Blocks.GroupBy(b => b.Device))
            {
                Console.WriteLine($"PLC {device.Key}:");
                foreach (IGrouping<string, BlockSpec> kind in device.GroupBy(b => string.IsNullOrEmpty(b.Kind) ? "Block" : b.Kind))
                    Console.WriteLine($"  {kind.Key,-10} {kind.Count(),5}   in {kind.Select(b => b.GroupPath).Distinct().Count()} folder(s)");
                foreach (IGrouping<string, BlockSpec> type in device.Where(b => b.Kind == "Block" || string.IsNullOrEmpty(b.Kind)).GroupBy(b => b.BlockType))
                    Console.WriteLine($"    {type.Key,-12} {type.Count(),5}");
                foreach (IGrouping<string, BlockSpec> package in device.Where(b => !string.IsNullOrEmpty(b.PackageId))
                             .GroupBy(b => $"{b.PackageId} v{b.PackageVersion}"))
                    Console.WriteLine($"  package {package.Key}: {package.Count()} item(s)");
            }
            ProgramCheck check = ProgramDbService.Check(content);
            foreach (string missing in check.Missing)
                Console.WriteLine($"  MISSING {missing}");
            foreach (string changed in check.Changed)
                Console.WriteLine($"  CHANGED {changed}");
            Console.WriteLine(check.IsClean ? "XML files: all present and unchanged." : $"XML files: {check.Missing.Count} missing, {check.Changed.Count} changed.");
            Environment.ExitCode = check.IsClean ? 0 : 1;
        }

        private static List<string> SplitList(string? value) =>
            (value ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        /// <summary>Dependencies of a set of root blocks: the block package they would form (ROADMAP B1).</summary>
        private static void BlockDeps(string projectOrPath, List<string> roots, string? device, List<string> withDbs, List<string> withTags, bool tree)
        {
            if (!TryReadProgram(projectOrPath, out ProgramDbContent content))
                return;
            List<string> devices = BlockDependencyService.Devices(content);
            string? plc = device ?? (devices.Count == 1 ? devices[0] : null);
            if (plc == null || !devices.Contains(plc, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine($"ERROR: choose the PLC with --device=<PLC> ({string.Join(", ", devices)}).");
                Environment.ExitCode = 2;
                return;
            }

            ProgramGraph graph = BlockDependencyService.Load(content, plc);
            BlockClosure closure = BlockDependencyService.Closure(graph, roots, withDbs, withTags);
            Console.WriteLine($"Program: {content.ProgramDir}   PLC {graph.Device}");
            Console.WriteLine($"Roots:   {string.Join(", ", closure.Roots.Select(r => r.Label))}");

            if (tree)
            {
                Console.WriteLine();
                Console.WriteLine("Dependency tree:");
                foreach (ProgramElement root in closure.Roots)
                    PrintTree(root, "  ", new HashSet<ProgramElement>());
            }

            Console.WriteLine();
            Console.WriteLine($"Package members ({closure.Members.Count}):");
            foreach (ProgramElement m in closure.Members)
                Console.WriteLine($"  {(closure.Roots.Contains(m) ? "ROOT" : "    ")} {m.Label,-45} {m.Spec.GroupPath}");

            Console.WriteLine();
            Console.WriteLine($"Global DBs used, not included ({closure.GlobalDbs.Count}){(closure.GlobalDbs.Count > 0 ? ": add with --with-db=<DB> or keep as requirement" : "")}:");
            foreach (ProgramElement db in closure.GlobalDbs)
                Console.WriteLine($"  {db.Label}");
            Console.WriteLine($"Instance DBs used ({closure.InstanceDbs.Count}): created by each project, not in the package");
            foreach (ProgramElement db in closure.InstanceDbs)
            {
                string? fb = db.References.FirstOrDefault(r => r.Kind == ReferenceKind.InstanceOf)?.Name;
                Console.WriteLine($"  {db.Name}{(fb == null ? "" : "  (instance of " + fb + ")")}");
            }
            List<string> tablesNotIncluded = closure.UsedTagTables
                .Where(t => !closure.Members.Any(m => m.Kind == "TagTable" && string.Equals(m.Name, t, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            Console.WriteLine($"Tag tables used, not included ({tablesNotIncluded.Count}){(tablesNotIncluded.Count > 0 ? ": add with --with-tags=<table> or keep as requirement" : "")}:");
            foreach (string table in tablesNotIncluded)
                Console.WriteLine($"  {table}");
            Console.WriteLine($"PLC tags used, not included ({closure.Tags.Count}):");
            foreach (IGrouping<string, KeyValuePair<string, string>> table in closure.Tags.GroupBy(t => t.Value))
                Console.WriteLine($"  {table.Key}: {string.Join(", ", table.Select(t => t.Key))}");
            if (closure.Constants.Count > 0)
            {
                Console.WriteLine($"User constants used ({closure.Constants.Count}):");
                foreach (IGrouping<string, KeyValuePair<string, string>> table in closure.Constants.GroupBy(t => t.Value))
                    Console.WriteLine($"  {table.Key}: {string.Join(", ", table.Select(t => t.Key))}");
            }
            if (closure.SystemConstants.Count > 0)
                Console.WriteLine($"System constants (from the hardware) ({closure.SystemConstants.Count}): {string.Join(", ", closure.SystemConstants)}");
            if (closure.SystemInstanceDbs.Count > 0)
            {
                Console.WriteLine($"Instance DBs of system instructions ({closure.SystemInstanceDbs.Count}): created by TIA, not in the package");
                Console.WriteLine("  " + string.Join(", ", closure.SystemInstanceDbs.Select(p => $"{p.Key} ({p.Value})")));
            }
            foreach ((ProgramElement user, string name) in closure.Missing)
                Console.WriteLine($"  WARN {user.Name} uses '{name}', not found in the program");
            foreach (string file in graph.Unreadable)
                Console.WriteLine($"  WARN unreadable XML: {file}");
            Environment.ExitCode = 0;
        }

        private static void BlockPackageAdd(string sourceDb, string projectOrPath, List<string> roots, string id, string? name,
            string? version, string? description, string? device, List<string> withDbs, List<string> withTags)
        {
            if (!File.Exists(sourceDb))
            {
                Console.WriteLine($"ERROR: catalog source not found: {Path.GetFullPath(sourceDb)}");
                Environment.ExitCode = 1;
                return;
            }
            if (!TryReadProgram(projectOrPath, out ProgramDbContent content))
                return;
            ProgramCheck check = ProgramDbService.Check(content);
            if (!check.IsClean)
            {
                Console.WriteLine($"ERROR: the program's XML files are not as extracted ({check.Missing.Count} missing, {check.Changed.Count} changed); see --program-info.");
                Environment.ExitCode = 1;
                return;
            }
            List<string> devices = BlockDependencyService.Devices(content);
            string? plc = device ?? (devices.Count == 1 ? devices[0] : null);
            if (plc == null || !devices.Contains(plc, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine($"ERROR: choose the PLC with --device=<PLC> ({string.Join(", ", devices)}).");
                Environment.ExitCode = 2;
                return;
            }

            BlockPackageDefinition? existing;
            using (var source = CatalogDatabase.Open(sourceDb))
                existing = CatalogDatabase.LoadBlockPackages(source)
                    .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            string? existingVersion = existing?.Version;

            // A new version keeps the name and description unless they are given again.
            BlockPackageDraft draft = BlockPackageService.FromProgram(content, plc, roots, withDbs, id,
                name ?? existing?.Name ?? string.Empty,
                version ?? BlockPackageService.NextVersion(existingVersion),
                description ?? existing?.Description ?? string.Empty,
                withTags);
            BlockPackageService.Save(sourceDb, draft);
            BlockPackageDefinition p = draft.Package;
            Console.WriteLine($"Block package '{p.Id}' v{p.Version} {(existingVersion == null ? "added to" : $"replaces v{existingVersion} in")} {Path.GetFullPath(sourceDb)}");
            PrintPackage(p, details: true);
            foreach (string warning in draft.Warnings)
                Console.WriteLine($"  WARN {warning}");
            Environment.ExitCode = 0;
        }

        private static void BlockPackageList(string catalog, string? publicKey, bool details)
        {
            List<BlockPackageDefinition> packages;
            var problems = new List<string>();
            if (catalog.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
            {
                using (var source = CatalogDatabase.Open(catalog))
                    packages = CatalogDatabase.LoadBlockPackages(source);
                string filesRoot = CatalogSourceFiles.FolderFor(catalog);
                problems.AddRange(packages.SelectMany(p => BlockPackageService.CheckFiles(filesRoot, p)));
                Console.WriteLine($"Catalog source {Path.GetFullPath(catalog)}: {packages.Count} block package(s)");
            }
            else
            {
                CatalogKey? trusted = publicKey == null ? null : CatalogKey.Load(publicKey).PublicOnly();
                ApprovedCatalog approved;
                try
                {
                    approved = ApprovedCatalog.Load(catalog, trusted);
                }
                catch (InvalidDataException ex)
                {
                    Console.WriteLine($"ERROR: {ex.Message}");
                    Environment.ExitCode = 1;
                    return;
                }
                packages = approved.BlockPackages;
                Console.WriteLine($"Approved catalog v{approved.Version} (signature OK): {packages.Count} block package(s)");
            }

            foreach (BlockPackageDefinition p in packages)
                PrintPackage(p, details);
            foreach (string problem in problems)
                Console.WriteLine($"  ERROR {problem}");
            Environment.ExitCode = problems.Count == 0 ? 0 : 1;
        }

        private static void AddBlockPackage(string projectOrPath, string packageId, string? catalogRoot, string? device,
            string? group, bool replace, bool dryRun, string? publicKey)
        {
            string programDir = ProgramDbService.ResolveProgramDir(projectOrPath);
            string? root = catalogRoot ?? TiaoSettings.Load().ApprovedCatalogRoot;
            if (string.IsNullOrWhiteSpace(root))
            {
                Console.WriteLine("ERROR: no approved catalog: give --catalog=<root> or set it with --set-approved-catalog.");
                Environment.ExitCode = 2;
                return;
            }
            CatalogKey? trusted = publicKey == null ? null : CatalogKey.Load(publicKey).PublicOnly();
            ApprovedCatalog catalog;
            try
            {
                catalog = ApprovedCatalog.Load(root!, trusted);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException)
            {
                Console.WriteLine($"ERROR: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }

            PackageInstallPlan plan;
            try
            {
                plan = BlockPackageInstallService.Plan(programDir, catalog, packageId, device, group, replace);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                Console.WriteLine($"ERROR: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }

            BlockPackageDefinition p = plan.Package;
            Console.WriteLine($"Block package '{p.Id}' v{p.Version} (approved catalog v{plan.CatalogVersion}) → {programDir}" +
                              (plan.ProgramExists ? string.Empty : "  (new program)"));
            Console.WriteLine($"PLC: {(plan.Device.Length == 0 ? "?" : plan.Device)}");
            foreach (string line in BlockPackageInstallService.Describe(plan))
                Console.WriteLine(line);

            if (!plan.CanApply)
            {
                Console.WriteLine("Not added: fix the errors above.");
                Environment.ExitCode = 1;
                return;
            }
            if (dryRun)
            {
                Console.WriteLine($"Dry run: {plan.Changes} change(s), nothing written.");
                Environment.ExitCode = 0;
                return;
            }
            if (plan.Changes == 0)
            {
                Console.WriteLine("The program already has this version of the package: nothing to do.");
                Environment.ExitCode = 0;
                return;
            }

            ProgramDbSummary summary = BlockPackageInstallService.Apply(plan);
            Console.WriteLine();
            PrintProgramSummary(summary);
            Console.WriteLine($"Package '{p.Id}' v{p.Version} added: {plan.Changes} change(s). Generate the program to import it into TIA.");
            Environment.ExitCode = summary.MissingFiles.Count == 0 ? 0 : 1;
        }

        private static void PrintPackage(BlockPackageDefinition p, bool details)
        {
            BlockPackageRequirements r = p.Requirements;
            Console.WriteLine($"  {p.Id,-24} v{p.Version,-6} {p.Members.Count,3} member(s)  roots: {string.Join(", ", p.Roots)}" +
                              (string.IsNullOrWhiteSpace(p.Name) || p.Name == p.Id ? "" : $"  — {p.Name}"));
            if (!details)
                return;
            foreach (BlockPackageMember m in p.Members)
                Console.WriteLine($"      {m.Role,-10} {(m.Kind == "Type" ? "UDT" : m.BlockType),-9} {m.Name}");
            if (r.GlobalDbs.Count > 0)
                Console.WriteLine($"      requires global DBs: {string.Join(", ", r.GlobalDbs)}");
            if (r.InstanceDbs.Count > 0)
                Console.WriteLine($"      instance DBs (created per project): {string.Join(", ", r.InstanceDbs.Select(d => $"{d.Name} ({d.Of})"))}");
            if (r.Tags.Count > 0)
                Console.WriteLine($"      requires {r.Tags.Count} PLC tag(s): {string.Join(", ", r.Tags.Take(12).Select(t => t.Name))}{(r.Tags.Count > 12 ? ", …" : "")}");
            if (r.Constants.Count > 0)
                Console.WriteLine($"      requires constants: {string.Join(", ", r.Constants.Select(t => t.Name))}");
            if (r.SystemConstants.Count > 0)
                Console.WriteLine($"      requires hardware identifiers: {string.Join(", ", r.SystemConstants)}");
            if (r.SystemInstanceDbs.Count > 0)
                Console.WriteLine($"      system instruction DBs: {string.Join(", ", r.SystemInstanceDbs.Select(d => $"{d.Name} ({d.Of})"))}");
        }

        private static void PrintTree(ProgramElement element, string indent, HashSet<ProgramElement> path)
        {
            Console.WriteLine(indent + element.Label);
            if (!path.Add(element))
                return;
            foreach (ElementReference r in element.References.Where(r => r.Target != null && r.Kind != ReferenceKind.GlobalDb))
            {
                if (path.Contains(r.Target!))
                    Console.WriteLine($"{indent}  {r.Target!.Label}  (recursive)");
                else if (r.Kind == ReferenceKind.InstanceDb)
                    Console.WriteLine($"{indent}  {r.Target!.Label}  (instance DB: requirement)");
                else
                    PrintTree(r.Target!, indent + "  ", path);
            }
            foreach (ElementReference r in element.References.Where(r => r.Kind == ReferenceKind.GlobalDb))
                Console.WriteLine($"{indent}  {r.Target!.Label}  (global DB)");
            path.Remove(element);
        }

        private static void ProgramToCsv(string projectOrPath, string? outputDir)
        {
            if (!TryReadProgram(projectOrPath, out ProgramDbContent content))
                return;
            string output = outputDir ?? TiaoPaths.CsvProjectDir(TiaoPaths.ProjectNameOfPath(content.ProgramDir));
            ProgramDbSummary summary = ProgramDbService.ToCsv(content.ProgramDir, output);
            Console.WriteLine($"Program database: {summary.DbPath}");
            Console.WriteLine($"CSV folder:       {Path.GetFullPath(output)}  (Blocks.csv + blocks\\, types\\, tags\\)");
            PrintCounts(summary);
            foreach (string missing in summary.MissingFiles)
                Console.WriteLine($"  WARN missing XML: {missing}");
            Environment.ExitCode = 0;
        }

        private static void CsvToProgram(string csvDir, string projectOrPath)
        {
            string programDir = ProgramDbService.ResolveProgramDir(projectOrPath);
            var issues = new List<ParseIssue>();
            ProgramDbSummary summary = ProgramDbService.FromCsv(csvDir, programDir, issues);
            PrintIssues(issues);
            if (issues.Any(i => i.Level == ParseIssueLevel.Error))
            {
                Console.WriteLine("Program NOT written (the existing one is unchanged).");
                Environment.ExitCode = 1;
                return;
            }
            PrintProgramSummary(summary);
            Environment.ExitCode = summary.MissingFiles.Count == 0 ? 0 : 1;
        }

        /// <summary>Reads Program\&lt;P&gt;\ProgramBlocks.db; on failure prints the error and sets exit code 1.</summary>
        private static bool TryReadProgram(string projectOrPath, out ProgramDbContent content)
        {
            try
            {
                content = ProgramDbService.Read(ProgramDbService.ResolveProgramDir(projectOrPath));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                Console.WriteLine($"ERROR: {ex.Message}");
                Environment.ExitCode = 1;
                content = new ProgramDbContent();
                return false;
            }
        }

        private static void PrintProgramSummary(ProgramDbSummary summary)
        {
            Console.WriteLine($"Program database: {summary.DbPath}");
            if (summary.BackupDir != null)
                Console.WriteLine($"  previous program kept in {summary.BackupDir}");
            PrintCounts(summary);
            foreach (string missing in summary.MissingFiles)
                Console.WriteLine($"  ERROR missing XML: {missing}");
        }

        private static void PrintCounts(ProgramDbSummary summary)
        {
            Console.WriteLine($"  PLCs {summary.Devices.Count}, folders {summary.Groups.Count}, " +
                              string.Join(", ", summary.ByKind.Select(k => $"{k.Key} {k.Value}")));
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
