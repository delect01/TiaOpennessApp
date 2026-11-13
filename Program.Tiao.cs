using System;
using System.Collections.Generic;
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
                        return Usage("--hardware-to-csv <P|hardware.db> [outputDir]   (default Exports\\<P>)");
                    HardwareToCsv(positional[0], positional.Length >= 2 ? positional[1] : null);
                    return true;

                case "--csv-to-hardware":
                    if (positional.Length < 2)
                        return Usage("--csv-to-hardware <csvDir> <P|hardware.db> [--catalog=<Catalog.csv>]");
                    CsvToHardware(positional[0], positional[1], Option("catalog"));
                    return true;

                default:
                    return false;
            }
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
                                : "NOT created";
                        }
                        catch (Exception ex)
                        {
                            goldenNote = "NOT created: " + ex.Message;
                        }
                    }
                }

                // Types: those of the given catalog first (keeps its type keys), then any new ones found.
                List<CatalogEntry> catalog = baseCatalog == null
                    ? new List<CatalogEntry>()
                    : HardwareDbService.LoadCatalogTypes(baseCatalog);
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
                if (!File.Exists(goldenAml))
                {
                    if (golden != null)
                    {
                        Console.WriteLine($"ERROR: golden AML not found: {golden}");
                        Environment.ExitCode = 1;
                        return;
                    }
                    Console.WriteLine($"(no golden AML at {goldenAml}: GSD devices will not be created)");
                    goldenAml = null;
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
            string output = outputDir ?? TiaoPaths.ExportsProjectDir(HardwareDbService.ProjectNameOf(hardwareDb));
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
