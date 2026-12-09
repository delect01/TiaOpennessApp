# TIAO Engineering - TIA Portal Openness (V21)

Engineering tool for TIA Portal V21 projects:

- **TIAO Engineering** (`Tiao\TIAO.exe`, WPF .NET 10): the desktop application. Projects,
  project editor from approved kits, hardware and program extraction / generation, catalog
  administration, CSV conversions.
- **Engine / CLI** (`TiaOpennessApp.exe`, .NET Framework 4.8): does all the TIA Portal work through
  the Openness API (Openness V21 only exists for .NET Framework 4.8). TIAO starts it for every TIA
  function and shows its log; every function is also a command line (see [`CLI.md`](./CLI.md)).
- **TiaOpenness.Core** (`Core\`, netstandard2.0): models, databases, catalog, kits, validation, shared
  by both.

> The phased plan and its history live in [`ROADMAP.md`](./ROADMAP.md) (section R: one app,
> database-first). The full command reference is [`CLI.md`](./CLI.md).

## Prerequisites

- TIA Portal V21 with Openness option installed
- .NET Framework 4.8 SDK / Developer Pack (engine) and .NET 10 SDK / Desktop Runtime (TIAO)
- Current user added to the local **`Siemens TIA Openness`** group
- The engine registered in the **Openness AllowList** (run `fix_allowlist.bat` as Administrator)

## Build and run

```cmd
build.bat      :: builds the engine and TIAO, then refreshes the Openness AllowList
TIAO.bat       :: starts TIAO Engineering
```

Without arguments, `bin\Debug\net48\TiaOpennessApp.exe` prints a summary of the commands.

## Allowlist Registration (after every rebuild)

```cmd
fix_allowlist.bat
```

Changes the executable's path, modification date or hash, so every rebuild must be
re-registered. The script self-elevates (UAC) and writes the TIA Portal Openness V21
entry (`HKLM\SOFTWARE\Siemens\Automation\Openness\AllowList\TiaOpennessApp.exe\Entry`)
using the official format: SHA-256 (base64) and the UTC last-write time. It is a
no-op when the current binary is already registered.

Status can be checked without elevation:

```cmd
bin\Debug\net48\TiaOpennessApp.exe --check-allowlist
```

Note: `Siemens.Automation.Portal.exe` must **not** have the "Run this program as
administrator" compatibility flag, otherwise non-elevated Openness applications
cannot start TIA Portal (`ERROR_ELEVATION_REQUIRED`).

## Data

Default data root `%USERPROFILE%\Documents\TIAO` (change it on the Projects page or with
`--set-data-root`):

```
TIAO\
  Catalog\       <Catalog>.db (+ .files\)          hardware catalog: types and kits (all projects)
  <Project>\
    Hardware\    <Project>.db (+ <Project>.aml)    devices, modules, networks, I/Q, I/O tags + CAx golden
    Program\     ProgramBlocks.db + blocks\ types\ tags\   program structure + SimaticML
    Csv\         *.csv                             .db <-> CSV conversions
```

Shared settings (TIAO and the engine): `%AppData%\TIAO\settings.json` — data root, approved catalog
folder (network share), private catalog key (administrators), engine path.

## Roles

| Mode | When | Pages |
|------|------|-------|
| User | default | Projects, Editor (projects only from approved kits; generation checks the signed catalog), Settings |
| Administrator | a valid private catalog key is configured in Settings | + Hardware, Program, Catalog, Types from TIA, CSV conversions |

## Main functions

| Function | TIAO page | CLI |
|----------|-----------|-----|
| Extract hardware from a TIA project | Hardware | `--extract-hardware` |
| Generate a TIA project from the hardware .db | Hardware | `--generate-hardware` |
| Extract program blocks (structure + SimaticML) | Program | `--extract-program` |
| Generate the program into a template clone | Program | `--generate-program` |
| Add the hardware types of a project to a catalog | Types from TIA | `--extract-catalog` |
| Kits, types, approved files, publish signed catalog | Catalog | `--kit-*`, `--catalog-publish`, `--catalog-verify` |
| Edit a project from kits, I/O tags, check, generate | Editor | `--add-kit`, `--assign-kits`, `--check-project-db`, `--generate-project-db` |
| .db <-> CSV | CSV conversions | `--hardware-to-csv`, `--csv-to-hardware`, `--program-to-csv`, `--csv-to-program` |
| Project info / network tree / new empty TIA project | — | `--project-info`, `--network-tree`, `--new-tia-project` |

## Project Structure

```
├── Tiao\                 # TIAO Engineering (WPF): shell, pages, Editor\, Admin\, EngineRunner
├── Program.cs            # engine CLI: legacy document pipeline, generation, blocks, catalog commands
├── Program.Tiao.cs       # engine CLI: TIAO data-layout commands (hardware / program / catalog .db)
├── Services\             # Openness services (connection, export, generation, CAx, blocks, tags)
├── Core\                 # TiaOpenness.Core: models, project / program / catalog databases, kits, validation
├── Shared\Wpf\           # Windows 11 (Fluent) theme for TIAO
├── installer\            # MSI definition (WiX)
├── CLI.md  ROADMAP.md  FUTURE-WORK.md
└── build.bat  TIAO.bat  fix_allowlist.bat  publish.bat
```

## Key API Patterns Used

```csharp
// Connect headless (no UI)
var portal = new TiaPortal(TiaPortalMode.WithoutUserInterface);

// Read any attribute via interface
IEngineeringObject obj = (IEngineeringObject)deviceItem;
string typeName = (string)obj.GetAttribute("TypeName");

// Device groups ("Devices & Networks")
foreach (DeviceGroup group in project.DeviceGroups) { string n = group.Name; }
if (group is DeviceUserGroup userGroup)
    foreach (DeviceUserGroup child in userGroup.Groups) { ... }
foreach (Device device in project.UngroupedDevicesGroup.Devices) { ... }

// Subnets and node interfaces
foreach (Subnet subnet in project.Subnets)
    foreach (Node node in subnet.Nodes) { string host = node.Parent.ToString(); }
```

## Notes

- GSD (third-party) devices cannot be created through `CreateWithItem` without the gsdml licence;
  they are recreated from a CAx golden export (`<Project>.aml`), see ROADMAP "GSD/CAx".
- The I/Q address space is shared across I/O devices: addresses are re-assigned to the source map
  in three passes (park, park conflicting, assign).
