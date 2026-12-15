# ROADMAP - Device generation from documents

> Tracking document for the `TiaOpennessApp` project.
> Each phase has a verification/approval gate. Tick the boxes as they are
> completed and update the **Global progress** table.
> Last update: 2026-12-02
> See [`README.md`](./README.md) for the current state of the application.

---

> The **README.md** describes the current state (read/export). This document
> is the execution plan (write/generation). If there is a discrepancy, the
> real code (`Program.cs`, `Services/`, `Models/`) is the source of truth.

## Global progress

| Phase | Status | Approved |
|-------|--------|----------|
| P0 - Foundations and preparation | Done | Yes |
| F1 - Import models | Done | Yes |
| F2 - Reference catalog | Done | Yes |
| F3 - CSV + XLSX readers | Done | Yes |
| F4 - Validator + dry-run | Done | Yes |
| P5 - Device generation | Done | Yes |
| P6 - Modules per slot | Done | Yes |
| P7 - Subnets | Done | Yes |
| P8 - Interfaces and IPs | Done | Yes |
| P9 - Full flow + auto-comparison | Done | Yes |
| D3 - I/O tags + hardware address map | Done | Yes |
| X - Engineering workbook import | Done (+ tag templates, robots, IO-Link, potential groups; verified in TIA 2026-12-02) | Yes (user test passed 2026-12-14) |
| F10+ - Future work | Pending | - |

---

## P0 - Foundations and preparation

- [x] Add **CsvHelper** (33.1.0) and **ClosedXML** (0.105.1) packages to `.csproj`; `dotnet build` OK (0 errors).
- [x] Unify the `OutputPath`/`ExportPath` configuration key - `appsettings.json` now defines `OutputPath`.
- [x] Extend `appsettings.json` with the **Import** section:
      `DevicesPath`, `ModulesPath`, `SubnetsPath`, `InterfacesPath`, `CatalogPath`, `TemplatePath`.
- [x] Create structure: `imports/docs/`, `imports/catalog/` (the sandbox project is created on the first generation attempt).

**Verification**: clean build and the app connects to TIA V21.
**Approval** -> F1.

- [x] Approved

---

## F1 - Import models (DTO, without TIA)

- [x] `Models/Generation/`: `GenerationDocument`, `DeviceSpec`, `ModuleSpec`, `SubnetSpec`, `InterfaceSpec`, `CatalogEntry` (+ enum `CatalogItemRole`). Compilation OK (0 errors).

**Verification**: compilation + instantiation tests.
**Approval** -> F2.

- [x] Approved

---

## F2 - Reference catalog (Catalog.csv) + seeding

- [x] Define `Catalog.csv` format (`TypeKey,MLFB,TiaVersion,Description,Role`).
- [x] Automatic seeding of candidates from real exports
      (`exports/network_devices.json` of AE82 -> 6 entries).
- [x] Distinguish `Role=Root` vs `Module` (CPU and IM -> Root; the rest -> Module; the wildcard rack is discarded).
- [x] New **`Services/CatalogService.cs`** (no TIA): `Load`, `Save`, `Merge` (idempotent by `TypeKey+TiaVersion`), `GenerateCandidates`.
- [x] Menu "4. Generate Catalog -> Catalog.csv" (from the open project) + CLI `--gen-catalog-from-export <json> [csv]`.
- [x] GATE: Manual approval of the Catalog.csv content (F2 -> F3).

**Verification**: every `TypeKey` of the sample docs resolves; no duplicates.
**Approval**: manual content review -> F3.

- [x] Approved

---

## F3 - CSV + XLSX readers + Excel template

- [x] `CsvGenerationReader` (CsvHelper).
- [x] `ExcelGenerationReader` + `ExcelTemplateGenerator` (headers + catalog dropdowns).
- [x] Parse errors with row/column (`ParseIssue` list; `Source:Row:Column`).
- [x] CLI: `--generate-template <xlsx> [catalogCsv]`, `--csv-to-xlsx <docsDir> <xlsx> [catalogCsv]`,
      `--verify-readers <docsDir> <xlsx>` (CSV<->XLSX equivalence by JSON).
- [x] Sample docs in `imports/docs/` (2 devices, 6 modules, 1 subnet, 3 interfaces -> real AE82 data).

**Verification**: same document in CSV and XLSX -> identical DTOs; malformed input -> clear errors.
**Approval** -> F4.

- [x] Approved

---

## F4 - Validator + dry-run report (before touching TIA)

Rules:
- [x] Valid names (TIA and PROFINET rules).
- [x] Uniqueness (device/subnet/interface).
- [x] Valid IPv4, unique per subnet.
- [x] Coherent subnet mask.
- [x] Slot collisions.
- [x] `TypeKey` present in catalog for TIA21.
- [x] Destination folder empty.

Output:
- [x] List of planned operations + `WARN`/`ERROR`.
- [x] CLI `--validate-docs <docsDir> [catalogCsv] [projectFolder]`.
- [x] Good AE82 docs -> "Result: 0 error(s), 0 warning(s). OK".

**Verification**: good docs = 0 errors; bad docs = expected errors.
**Approval**: dry-run of a real case -> P5.

- [x] Approved

---

## P5 - Device generation (Openness)

- [x] `DevicesGenerationService`: `Find(name)` first (idempotency) + `CreateWithItem` (identifier by MLFB).
- [x] Per-item `try/catch` and report; attempt MLFB with and without spaces; optional firmware suffix.
- [x] CLI `--gen-devices-sandbox <docsDir> [catalogCsv] [outJson]`.
- [x] Validation + sandbox project create/open pipeline (NewProjectPath/NewProjectName).
- [x] `Identifier` column in the catalog (`OrderNumber:.../Vfw`) - the exact type requires firmware; obtained via `--dump-type-id` from the real project.
- [x] Real test: `PLC_82` (S7-1500 + CPU 1515-2 PN) and `ET200SP_01` (ET200SP + IM 155-6 PN ST + BA) created; re-run -> `0 created, 2 already existed`.

**Verification**: in the sandbox, devices exist with the correct type; re-run does not duplicate.
**Approval** -> P6.

- [x] Approved

---

## P6 - Modules per slot

- [x] `ModulesGenerationService`: `HardwareObject.PlugNew(typeIdentifier, name, positionNumber)`.
- [x] Slot occupancy detection via `target.Items.Find(slot)` (idempotency); `CanPlugNew` first.
- [x] Skip the device root item and modules without slot (e.g. BA) with justified skip.
- [x] CLI `--plug-diagnose <projectPath>` (free slots + CanPlugNew per identifier).
- [x] `PositionNumber` in the export; `--export-project` (renamed `--export-docs` in D1) added.
- [x] Real AE82 slots discovered: IM@0, BA@127, DQ@1, DI@2, Server@3 -> `Modules.csv` fixed (were 1/4/5/63).
- [x] Real test: DQ16@1, DI16@2, Server@3 plugged; re-run idempotent (0 plugged, 6 skips); export = real positions.

**Verification**: modules in correct slots in TIA.
**Approval** -> P7.

- [x] Approved

---

## P7 - Subnets

- [x] `project.Subnets.Find(name)` -> if missing: `SubnetComposition.Create(typeIdentifier, name)`.
- [x] Exact `typeIdentifier` confirmed on the first test: **`System:Subnet.Ethernet`** (not `"PN/IE"`; `"PROFIBUS"` -> `System:Subnet.Profibus`).
- [x] `SubnetsGenerationService` + `--dump-subnets <projectPath>` diagnostic.
- [x] Real test: subnet `FIELD BUS` created in the sandbox (same type as real AE82); re-run idempotent -> `0 created, 1 already existed`.

**Verification**: subnets exist and are well named.
**Approval** -> P8.

- [x] Approved

---

## P8 - Interfaces and IPs (nodes)

- [x] Locate interface (`GetService<NetworkInterface>()` + `Nodes`).
- [x] Assign `IPAddress`/`SubnetMask` (via attributes, mirror of the read path).
- [x] `node.ConnectToSubnet(subnet)`.
- [x] Exact write attributes confirmed on the first test: **`Address`** and **`SubnetMask`** live on the `Node`; connection via `Node.ConnectToSubnet(subnet)`.
- [x] Note: `PnDeviceName` is **read-only** on `Node` in V21 (auto-naming `PnDeviceNameSetDirectly=False`; the real AE82 also uses generated names) -> the app reports it as non-fatal and keeps auto-naming.
- [x] Real test: sandbox matches AE82 (X1 `172.16.82.2` @ FIELD BUS, X2 `172.16.0.82` not connected, IE1 `172.16.82.3` @ FIELD BUS; masks `255.255.255.0`); re-run idempotent (`3 skipped, 0 errors`).

**Verification**: correct IPs and connections in TIA (offline check and, if permissions allow, online diff).
**Approval** -> P9.

- [x] Approved

---

## P9 - Full flow integration + auto-comparison

- [x] New menu in `Program.cs`: "Generate project from documents" -> full pipeline, final per-item report, `Save()`.
- [x] Self-check: generate the project from the documents; then use
      `DevicesAndNetworksService.ExportNetworkDevices()` on the generated project and on the source
      to produce a topology diff report (devices, modules, IPs, subnets).

**Final verification**: diff report = zero differences (or explained differences).
Real test (2026-09-15, elevated + real AE82 reference export): `--generate-project imports/docs imports/catalog/Catalog.csv exports/real_network_devices.json`
-> devices 2, modules 7, interfaces 3, subnets 1 compared; **0 differences, 5 explained (naming only); PASSED**.
Artifacts: `exports/sandbox_network_devices.json`, `exports/topology_diff.json`.
Offline tool: `--diff-topology <expected.json> <actual.json>`.
**Final approval**. Approved.

- [x] Approved

---

## F10+ - Future work (out of this plan, same pipeline)

- [ ] Blocks + DBs — **implemented, pending round-trip verification** (2026-11-02):
      SimaticML export (`BlocksExportService`, `--export-blocks`, `Blocks.csv` + `blocks/`)
      and import into a template clone (`BlocksGenerationService`, `PlcBlockComposition.Import`,
      dependency order GlobalDB→FC→FB→InstanceDB→OB, compile, save only if clean;
      `--generate-blocks`). Know-how protected blocks are skipped. Included in
      `--roundtrip-test` (export → import → re-inspect, `Blocks` summary line); not yet part
      of `--generate-project`.
- [x] Tag tables (`PlcTagComposition.Create`; see `TagsGenerationService` + `IoTags.csv`, done 2026-09-21).
- [ ] HMI.

### Done outside the original plan (2026-09-21)

- [x] **I/O tag export + generation** (`TagsExportService`, `TagsGenerationService`, `IoTags.csv`): 650 tags exported from TEST_TIAO and recreated idempotently in the generated project (`Tags: 650 re-exported, source 650`).
- [x] **Manual I/Q hardware address map** (`TagsExportService.ExportModuleAddresses`, `ModuleAddressSpec`, `ModuleAddressesGenerationService`, `ModuleAddresses.csv`): reproduces the source sparse byte addressing on the generated project. Global (shared address space) three-pass conflict resolution. Verified: 74 addresses applied; ETH03/ETH04/ETH05 match TEST_TIAO; round-trip `HwAddr` discrepancies = 60 GSD-only rows.

> Blocks, DBs and HMI remain as the next extension.

---

## E - Project editor with approved catalog (agreed 2026-11-10)

Goal: engineers create new TIA projects only from **administrator-approved
elements**, editing project data in forms instead of CSV files. The SQLite
project database is the single source of truth; CSV stays as an
exchange/backup format.

### Decisions

| Topic | Decision |
|---|---|
| Editor type | Windows desktop (WPF), single user per project |
| Master data | `project.db` (SQLite) in a project folder; CSV only for exchange |
| Scope v1 | Devices, modules, subnets, interfaces, I/Q addresses, I/O tags, program blocks |
| Roles | **Administrator**: separate app (`TiaCatalogAdmin`), installed only on admin PCs. **User**: editor only |
| Approved catalog | Network share, read-only for users, **signed** (private key only on admin PCs) |
| Locked for users | Hardware definition (TypeKey, order no., firmware, slot, GSD), I/O address layout (I/Q start/length, IO system), network structure (subnets, interface→subnet), program blocks (selection, numbers, XML) |
| Free for users | Device names, IP, PROFINET name, comments; I/O tags (name/type/comment free, address must lie inside an approved module I/Q range) |
| Adding hardware | Users add **kits** only (approved device + fixed modules/addresses/interfaces/blocks) |
| Enforcement | `TiaOpennessApp` verifies the catalog signature and refuses to generate if anything is unapproved or a locked field differs from its kit |

### Components

| Component | Target | Content |
|---|---|---|
| `TiaOpenness.Core` | `netstandard2.0` | Models, DB schema/repositories, `ValidationService`, catalog, signature verification. No Openness, no UI |
| `TiaCatalogAdmin` | WPF .NET 8 | Catalog/kit/template/block-library editor; signs and publishes catalog versions |
| `TiaTopologyEditor` | WPF .NET 8 | Project editor for users (kits + free fields + I/O tags) |
| `TiaOpennessApp` | `net48` (existing) | TIA export; generation from `project.db` with approval check |

Approved catalog layout on the share:

```
\\server\TIA-Approved\
  catalog-vNN\  catalog.db + catalog.sig   types, kits, locked-field rules
                templates\*.ap21           approved template projects
                blocks\...                 approved block library (SimaticML)
  current.txt   -> catalog-vNN
```

Each project records the catalog version it was built with; a project is
validated against that version while it exists on the share, otherwise it must
be upgraded ("Upgrade to current catalog" with a change preview).

### Phases

#### E0 - Foundations (console-testable, no UI)
- [x] Extract `TiaOpenness.Core` (models, validation, catalog, DB layer); `TiaOpennessApp` references it.
      Done 2026-11-10: `Core\TiaOpenness.Core.csproj` (`netstandard2.0`) holds `Models\` and the 15
      TIA-independent services; namespaces kept (`TiaOpennessApp.*`) to avoid churn. The app stays at
      the repo root and excludes `Core\**` from its own compile items.
- [x] Project DB schema v2 + versioning + automatic migration from v1.
      Done 2026-11-10 (`Core\Services\ProjectDatabase.cs`): version in `PRAGMA user_version`, one
      transaction per upgrade step; v2 adds `project_info` (created, source, catalog version),
      `blocks` (Blocks.csv manifest, round-trips through options 4/5), unique IP and PROFINET name
      per subnet, unique I/O tag name per PLC (TIA rule: unique across all tag tables).
      CLI `--db-info <db>` shows version/counts and upgrades old databases.
      Changed from plan: **no FK `module_addresses` → `modules`** — GSD submodules (e.g.
      `MC120/UM1_PD`) are address rows without a module row; checked by the validator instead.
      **Kit instances** are deferred to the v3 migration in E1, once the kit format exists.
      Verified: CSV → DB → CSV identical for all files; duplicate tag rejected with file/row; a v1
      database built by the previous binary upgrades to v2 with all rows intact.
- [x] Approved catalog package format + signing / signature verification (types only; kits and
      locked-field rules are added in E1).
      Done 2026-11-10 (`Core\Services\ApprovedCatalog.cs`): package `catalog-vNN\` = `catalog.db`
      (types) + approved files + `manifest.json` (SHA-256 per file) + `catalog.sig` (RSA-3072,
      SHA-256, PKCS#1 over the manifest bytes); share root `current.txt` names the current package.
      Verification rejects: wrong/other key, edited manifest, modified/missing/unlisted files,
      `current.txt` pointing outside the share. `catalog.db` is read from the verified bytes.
      Trusted public key = embedded resource `Core\Security\catalog-public-key.json` (absent →
      nothing verifies). Private keys are git-ignored (`*private-key*.json`).
      CLI for the administrator until E1: `--catalog-keygen`, `--catalog-publish`, `--catalog-verify`.
- [x] `DbGenerationReader : IGenerationReader` + CLI `--generate-project-db`, with the approval check.
      Done 2026-11-11: `DbGenerationReader` (project.db → `GenerationDocument`, read-only, requires
      schema v2), `ApprovalService` (E0 rules: every device/module type approved, device types are
      station/root types, project order number + type identifier equal the approved ones; project
      catalog version, if recorded, must match), generation uses the **approved** types only.
      `--check-project-db` (no TIA) and `--generate-project-db` share `PrepareProjectDb`; the
      generation pipeline now also accepts an already-read document. `--public-key=<file>` is for
      tests only. Verified without TIA: approved project passes; unapproved type, changed order
      number and a catalog signed with another key are refused with reasons.
      Pending: a TIA run of `--generate-project-db` with the real signed catalog; menu option (E4).
- [x] Import an `exports\` folder into a new project folder (CSV → `project.db`, block XML → `blocks\`).
      Done 2026-11-11 (`Core\Services\ProjectFolderService.cs`, CLI `--create-project <exportsDir>
      <projectFolder> [approvedCatalogRoot]`): `project.db` + `blocks\ types\ tags\`; checks every
      block list entry has its file inside the folder; with a catalog, records `catalog_version` only
      if the project is approved. Refuses a non-empty target or a target inside the export folder;
      removes the half-created folder on errors. Verified: 325 sources copied, 650 tags, approved v1.
- [x] Also done in E0 (2026-11-11): new or renamed **GSD devices** are imported by cloning a
      same-type device inside the golden AML (`GoldenAmlCloner`), verified in TIA with UM6B_PR /
      UM7A_PR; validator rejects **overlapping I/Q ranges** per IO system.
- **Gate:** generate a TIA project from a `.db` from the console; a tampered `.db` or catalog is refused with clear reasons.
  **Status 2026-11-11:** refusals verified without TIA; generation from a CSV export with new GSD devices verified in TIA (option 3). Pending: one TIA run of `--generate-project-db` with the real signed catalog.

#### E1 - Kits + `TiaCatalogAdmin`

Kit decisions (2026-11-12):

| Topic | Decision |
|---|---|
| I/Q start address | **Automatic, next free** in the IO system; the kit fixes only the length per submodule |
| Tags | **Tag templates** in the kit: names with `{DEVICE}`, address = offset inside a kit submodule; users may add more free tags (inside module ranges) |
| Blocks | **Later** (after E1). When done: per-copy FB/DB from a template with `{DEVICE}`, the user chooses the zone folder |
| First kit | **SEW MDX61B+DFE32B** (GSD, submodule `PD · 06 process data words`, I/Q 96 bits). Note: the program reaches the drive through the HW identifier `{DEVICE}~PD`, not I/O tags, so this kit has no tag templates |

Steps:
- [x] E1.1 Catalog database v2 with kits (device type + firmware, modules/slots, interfaces + subnet
      role + IO system, submodule I/Q lengths, tag templates); admin **catalog source** database
      published as the signed `catalog.db`; derive a kit from an example device of a project
      (`--kit-from-device`); publish/verify read kits.
      Done 2026-11-12: `Models\Catalog\KitDefinition.cs`, `CatalogDatabase` (schema v1 types → v2
      `kits`, one JSON definition per kit, validated on save and again on publish), `KitService`
      (derive from a device, `{DEVICE}` placeholder, tag address → bit offset in the submodule),
      `ApprovedCatalog.PublishFromSource` + `Kits`/`FindKit`. CLI `--catalog-source-init`,
      `--kit-from-device`, `--kit-list`; `--catalog-publish` accepts the source `.db`.
      Verified: SEW kit from UM6A_PR, Fanuc kit from ROBOT1 (warns about 2 tags without the device
      name), ET200SP layout from ETH05 (`{DEVICE}_1`...); published as v2 and listed; v1 packages
      still load (0 kits).
- [x] E1.2 Project schema v3 (`devices.kit_id`); kit detection when creating a project from an
      export; approval check: every device belongs to an approved kit and its locked fields match.
      Done 2026-11-12. Decision taken while testing: **modular kits** (head kit + approved
      modules) for stations whose layout differs per copy (ET200SP, SEW UFR gateway); fixed kits
      for identical devices (SEW drive, robot, CPU). `KitModuleOption` = allowed module by catalog
      type or, for GSD submodules, by I/Q layout (`{MODULE}` placeholder), optional slot range and
      max count. `KitMatcher` compares only locked fields (type, firmware, modules/slots,
      interfaces subnet + IO system, I/Q lengths) — IP, PROFINET name, start addresses and tags
      are free. `--kit-from-device` takes several devices + `--modular`; `--assign-kits`;
      `--create-project` links kits automatically; `KitId` column in Devices.csv.
      Verified: 6 kits derived from the real project, all 17 devices linked and approved (v4);
      refused: unknown kit, module type not allowed, other firmware, other I/Q length.
- [x] E1.3 Kit instancing in Core: add a kit copy to `project.db` (name, IP, PROFINET name) with
      next-free I/Q addresses and tags from templates (used by the editor in E2).
      Done 2026-11-12 (`KitInstanceService`, CLI `--add-kit`): one transaction; device + `kit_id`,
      fixed + chosen modules (modular kits: `--module=<option>:<name>:<slot>`, allowed type, slot
      range, max count, no repeated slot/name), interface with the kit's subnet/IO system and the
      project's IO-system number, I/Q at the **first free common start** for I and Q of each
      submodule in that IO system, tags from templates on the PLC that owns the I/O tags; the copy
      is checked against its kit before writing. Verified: SEW drive (I/Q 68), ET200SP with 3
      modules, SEW gateway with 2 GSD submodules, Fanuc kit with tag templates (`ROBOT2_RES_1
      %IW1027` = DIO_1 980 + 47); project still approved and valid; refused: repeated name / IP /
      PROFINET name, unknown kit, module not allowed, modules on a fixed kit, repeated slot, bad IP.
      Note: a copy from a newer catalog version than the one recorded in the project makes the
      project fail approval until it is upgraded (E4 "upgrade to current catalog").
- [~] E1.4 `TiaCatalogAdmin` (WPF): types, kits, templates/block library list, publish.
      First version 2026-11-12 (`CatalogAdmin\TiaCatalogAdmin.csproj`, net10.0-windows, uses Core;
      built by `build.bat`): open/create the catalog source, import types from Catalog.csv; kit
      list + detail (name, description, firmware, comment editable; fixed part read-only; allowed
      modules with min/max slot and max count; tag templates editable); "New kit from device"
      (export folder or project.db, one device = fixed kit, several = modular); delete kit;
      Publish tab (folder, next version suggested from `current.txt`, private key, approved-files
      folder; warns if the key is not the one built into the apps) and Verify with the built-in key.
      Settings remembered in `%AppData%\TiaCatalogAdmin\settings.json`.
      Tested hands-on by the administrator (2026-11-12): OK.
      Gaps closed (2026-11-12): **Types** tab add/edit/delete one type (key without spaces and type
      identifier required; delete refused while a kit uses the type, also as allowed module);
      **Files** tab for approved files kept in `<source>.files\{templates,blocks,other}` next to the
      catalog source (add files, add a whole folder such as a TIA template project, remove, open
      folder); every publish copies and signs them (also `--catalog-publish <source>.db`). The
      Publish tab no longer asks for an extra folder.
- **Gate:** first real signed catalog with the SEW kit; a project with a new SEW drive added from
  the kit passes the approval check and generates in TIA.

#### E2 - Editor: hardware
- [x] New project / open / new from export / export CSV. (Choosing an approved TIA template is
      done at generation time, E4.)
- [x] Tree Subnets › Devices › Modules; add kit → name, IP, PROFINET name; locked fields read-only.
      First version 2026-11-12 (`Editor\TiaTopologyEditor.csproj`, net10.0-windows, built by
      `build.bat`): catalog verified with the key **built into the app** (no override), project tied
      to its recorded catalog version; tree (devices without kit in red); device detail with kit /
      type / firmware / modules / I/Q greyed, comment + IP + PROFINET name per interface editable
      (unique IP / name per subnet); add device from kit (fixed or modular: allowed module, name,
      slot; extra interfaces e.g. CPU X2); delete device; check (approval + validation); export CSV.
      Core: `ProjectEditService` (create empty, edit free fields, delete, check); kit copies now
      create missing subnets from the kit and number new IO systems from 100; IP/name per interface.
      Verified in Core: empty project → CPU (CAMPO 100 + DATOS 101) + SEW drive + ET200SP → check
      0 errors / 0 warnings; duplicate IPs refused; delete removes all rows.
      Security fix: `--generate-project-db` refuses `--public-key` (only the built-in key).
      Not yet: rename a device, add/remove modules of an existing device (E3).
- **Gate:** a project's hardware built only from kits. Passed: hands-on test by the user with the real catalog (2026-11-12).

#### E3 - Editor: I/O tags
- [x] Grid with filters, paste from Excel, bulk address shift, range check against approved module ranges.
- [x] Device changes left from E2: rename a device; add / remove modules of an existing modular copy.
      Done 2026-11-12. Core `TagService` (validate, save all in one transaction, paste
      `Name⇥Type⇥Address[⇥Comment⇥Table]`, shift by bytes): name ≤128 chars without `"`, unique per
      PLC; type/address width (Bool → `%I10.3`, Int → `%IW20`, DInt → `%ID8`...); address must lie in
      an approved I/Q range of the PLC's IO systems, and the owning device/module is derived from it.
      **Decision (user):** that rule is an **error for new or changed tags** and only a **warning for
      existing unchanged tags** (the real project has 15 tags without hardware behind them, which TIA
      allows); Check project lists them as warnings. `ProjectEditService.RenameDevice` (FK cascade +
      module/submodule names + default PROFINET name + optional tag names) and `RemoveModule`
      (fixed modules refused, tags block unless removed with them); `KitInstanceService.AddModule`
      (allowed type, slot free/in range, max count, next free I/Q, kit re-check).
      Editor: "I/O tags…" window (filters PLC/device/table/search, add, delete, paste, shift,
      validate, save, issues list with go-to-row, unsaved-changes prompt), device buttons Rename…,
      Tags of this device…, Add module…, Remove module.
      Verified in Core on the real project copy: 650 tags → 0 errors / 15 warnings; changed tag out of
      range → error; new valid tag linked to `ETH04/ETH04_6`; rename ETH05→ETH07 keeps kit + 87 tags;
      add DI16 slot 30 → `I10`; removal rules; check 0 errors.
- **Gate:** tag list complete and validated. Pending hands-on test of the screens.

#### E4 - Generation + packaging
- [ ] Validate / Generate buttons (runs `TiaOpennessApp`, live log); catalog upgrade.
- [ ] `publish.bat` + installers (users: editor + TiaOpennessApp; admins: + TiaCatalogAdmin).
- **Gate:** end-to-end: new project from kits → generated TIA project compiles.

### Open points
- Exact kit content (proposal above) to be confirmed with the first real kit.
- Change history: start with an automatic `project.db` backup before each generation.

---

## R - Reorganization: one app, database-first (agreed 2026-11-13)

Goal: replace the three current programs (console menu, `TiaCatalogAdmin`,
`TiaTopologyEditor`) with **one WPF application** (working name **TIAO**).
Every TIA artefact (hardware, catalog, program) is stored in a **SQLite .db**
first; CSV becomes an optional conversion. E4 (generation from the editor,
packaging) is absorbed by this section.

### Decisions

| Topic | Decision |
|---|---|
| Single app | One WPF GUI holds every main function; the console text menu disappears |
| CLI | **Every** function (main and secondary) stays runnable from the CLI |
| Architecture | GUI = WPF **.NET 10** (Fluent theme). TIA work runs in a **net48 engine** process (today's `TiaOpennessApp`, which is also the CLI) — Openness V21 ships only `PublicAPI\V21\net48`. The GUI starts the engine and shows its log live |
| Roles | Same install for everybody; **admin functions enabled only in Admin mode** (catalog, publish, free extract/generate). Users: editor + generate from their own project |
| Data root | `%USERPROFILE%\Documents\TIAO` (configurable) |
| Multiple projects | One subfolder / file per TIA project (no overwriting) |

### Data layout

```
TIAO\
  Catalog\   <Catalog>.db (+ .files\)     hardware module catalog (+ kits), shared by all projects
  <Project>\                              (project-first layout since R3.1)
    Hardware\  <Project>.db (+ .aml)      devices, modules, subnets, interfaces, I/Q, tags (schema v3) + CAx golden
    Program\   ProgramBlocks.db           program structure: folders, blocks, number, type, language, XML hash
               blocks\ types\ tags\       SimaticML as exported by TIA (folder tree preserved)
    Csv\       *.csv                      .db <-> CSV conversions (both directions)
```

### Main functions

| Section | Function | Direction |
|---|---|---|
| Hardware | Extract devices + modules from a TIA project | TIA → `Hardware\<P>.db` |
| Hardware | Generate the TIA hardware project | `Hardware\<P>.db` → TIA |
| Catalog | Generate the hardware module catalog | TIA → `Catalog\<C>.db` |
| Catalog | Types, kits, files, publish (today's `TiaCatalogAdmin`) — admin | |
| Program | Extract program blocks + structure | TIA → `ProgramBlocks.db` + XML |
| Program | Generate the TIA program | `ProgramBlocks.db` + XML → TIA |
| Conversions | .db → CSV and CSV → .db | `Csv\<P>\` |
| Editor | Project editor from kits (today's `TiaTopologyEditor`) | |
| *Future* | Program-block catalog (.db) + program editor (like the topology editor) | |

### Phases (proposal)

#### R0 - Data root + settings
- [x] `TiaoPaths` in Core: root (env `TIAO_ROOT` → settings `DataRoot` → `Documents\TIAO`),
      per-project paths (`HardwareDb`, `CatalogDb`/`CatalogFilesDir`, `ProgramBlocksDb`/`ProgramBlocksXmlDir`,
      `CsvProjectDir`), `ProjectNameFrom(.ap21 path)`, `SafeName`, `EnsureFolders`.
- [x] `TiaoSettings`: shared `%AppData%\TIAO\settings.json` (`DataRoot`, `ApprovedCatalogRoot`,
      `Remembered` values; env `TIAO_SETTINGS` overrides the file).
- [x] CLI: `--paths [--create]`, `--set-data-root <dir>|--default`, `--set-approved-catalog <dir>|--default`.
- Note: the old `AppPaths` (installed mode) already creates `Documents\TIAO\{imports,exports,catalog}`;
  same folder as `Catalog` on Windows. Old defaults are retired in R3. (2026-11-13: data folder `Exports` renamed `Csv`.)
- **Gate:** CLI tested with a temporary settings file (default / settings / env root, create, reset, usage error).

#### R1 - Engine: hardware + catalog to .db, conversions
- [x] `--extract-hardware`: TIA → `Hardware\<P>.db` (CSV only as an internal temp step) + golden
      `Hardware\<P>.aml` for GSD devices; types from `--catalog` kept, new ones added.
- [x] `--generate-hardware`: `Hardware\<P>.db` → TIA (option 3 pipeline, DB input, types stored in the
      .db, golden `Hardware\<P>.aml`). Admin function: no approved-catalog check.
- [x] Catalog-wide GSD devices AML: `--catalog-set-gsd-aml` / *Catalog › Files › GSD devices AML…* builds
      `gsd/gsd-devices.aml` (GSD devices only, renamed `GSDLIB_`, no subnets/links), published and signed.
      `--generate-hardware` and `--generate-project-db` use it when the project has no (or an empty) golden.
      `--extract-hardware` no longer leaves a 0-byte golden (TIA log kept as `<P>.aml.log`).
      Clone template: `GSDLIB_<same name>`, else same type with the best module-name match, else same
      GSDML file. Verified in TIA on TEMPLATE with only the catalog AML: 16 devices, 122/122 addresses,
      382 tags, 0 errors.
- [x] `--extract-catalog`: TIA → `Catalog\<C>.db` (catalog source .db; adds missing types, keeps kits).
- [x] `--hardware-to-csv` / `--csv-to-hardware`: `.db` ↔ CSV in `Csv\<P>\`; a failed import leaves
      the existing .db unchanged, the previous one is kept as `.db.bak`. Core: `HardwareDbService`.
- [~] Engine output protocol for the GUI → moved to R3 (exit codes 0/1/2 already uniform here).
      **Closed 2026-12-14 (user decision): not built.** The GUI keeps the live log and the exit code;
      no progress or structured result protocol.
- [x] Retire the old `AppPaths` defaults (`imports`/`exports`/`catalog`) — done 2026-12-14 (user request):
      no default folders, nothing creates them, legacy commands need an argument or the explicit
      `Import:*`/`Export:*` keys in appsettings.json, otherwise they stop with `ERROR` and exit 1.
- **Gate:** conversions tested offline (CSV → .db → CSV identical, failed import keeps the .db).
  Pending: user run in TIA of extract-hardware → generate-hardware → extract-catalog.

#### R2 - Engine: program blocks
- [x] `ProgramBlocks.db` v1 (Core `ProgramDbService`): `program_info`, `blocks` (PLC, group path, kind,
      name, namespace, number, auto-number, type, language, layout, title, comment, XML path, SHA-256,
      size, import order), view `program_tree`.
- [x] `--extract-program`: SimaticML into `Program\<P>\blocks\` (folder tree kept); UDTs in `types\`
      and tag tables in `tags\` next to it (as `--export-blocks`); built aside, swapped in, old kept as `.bak`.
- [x] `--generate-program`: `ProgramBlocks.db` → template clone (option 6 / `--generate-blocks` engine,
      refactored to take an already-read document); refuses missing XML, and changed XML unless `--force`.
- [x] `--program-info`, `--program-to-csv`, `--csv-to-program` (`Blocks.csv` + XML folders).
- **Gate:** offline: CSV → .db → CSV identical (325 items: 274 blocks, 46 UDT, 5 tag tables; all XML
  identical); changed XML detected and generation refused; failed import keeps the program.
  Pending: user run in TIA of extract-program → generate-program on the generate-hardware result.

#### R3 - Unified WPF app
- [x] **R3.1 Project-first data layout** (user request 2026-11-13): one folder per project holding its
      three data folders, instead of one project subfolder inside each data folder. The catalog is
      not per project and stays at the root:
      ```
      TIAO\
        Catalog\  <Catalog>.db (+ .files\)
        <Project>\
          Hardware\  <Project>.db  (+ <Project>.aml golden)
          Program\   ProgramBlocks.db + blocks\ types\ tags\
          Csv\       *.csv (+ blocks\ types\ tags\ for the program)
      ```
      Change `TiaoPaths` (`HardwareDb`, `HardwareGoldenAml`, `ProgramProjectDir`, `CsvProjectDir`, `--paths`),
      the `.bak` / `.new` swap folders, docs; offer to move existing `Hardware\`, `Program\`, `Csv\`
      content to the new layout.
      Done: `TiaoPaths` rewritten (`ProjectDir`, `ListProjects`, `ProjectNameOfPath`, reserved name `Catalog`),
      `--migrate-layout [--dry-run]` (Core `TiaoLayoutMigration`, never overwrites), `--paths` lists projects.
      Hardware .db imports ignore `Blocks.csv` (program and hardware share `<P>\Csv\`); `--hardware-to-csv`
      no longer deletes the program's `Blocks.csv`. Tested on a copy of the user's TIAO folder.
- Decisions (2026-11-13): app name **TIAO Engineering** (`TIAO.exe`); **Admin mode = a valid catalog
      private key configured** in the shared settings (no lists to maintain).
- [x] **R3.2 Shell** `Tiao\TIAO.csproj` (net10.0-windows, Fluent, `TIAO.exe`, `TIAO.bat`, in `build.bat`):
      header project selector, navigation (Projects, Hardware, Program, Catalog, CSV conversions), log panel
      (live engine output, Stop = kill process tree, Copy/Save/Clear), status bar with the result.
      `EngineRunner` starts `TiaOpennessApp.exe` (settings `Engine:Path` → `engine\` next to TIAO.exe →
      source tree `bin\<cfg>\net48`) with the CLI commands of R0–R3.1; exit code 0/1/2 shown as OK / errors /
      wrong parameters. Pages remember their fields in the shared settings. Tested: all pages render;
      `--program-info` and `--hardware-to-csv` run from the GUI. Pending: user run of the TIA functions.
- [x] **R3.3** Editor and catalog admin inside TIAO; Admin mode.
      - Admin mode (Core `TiaoAdmin`): settings `PrivateKeyPath` → file with a private part whose key id is the
        embedded public key. User mode shows Projects, Editor, Settings; Admin adds Hardware, Program,
        Catalog, Types from TIA, CSV conversions. Header shows the mode.
      - `Tiao\Editor\EditorView` (was TiaTopologyEditor): edits `<P>\Hardware\<P>.db` of the header project;
        New project (in the data root, `ProjectEditService.CreateEmptyDatabase`), Link kits / approve
        (`LinkKitsAndApprove`: kit assignment + approval + catalog version), Generate in TIA (engine
        `--generate-project-db` with the approved catalog and `<P>.aml`). Dialogs copied to `Tiao\Editor`.
      - `Tiao\Admin\CatalogAdminView` (was TiaCatalogAdmin): kits, types, files, publish; default source
        `Catalog\Catalog.db`; `AdminSettings` backed by the shared settings (share root = approved catalog,
        private key = Admin key).
      - Settings page (approved catalog, private key + mode, engine); one-time import of the old
        `%AppData%\TiaTopologyEditor` / `TiaCatalogAdmin` settings; log panel hidden on full pages,
        shown when the engine runs.
      - Tested on a copy of the data: Admin mode with the real key, editor opens TEST_TIAO with catalog
        v1.0.2, Link kits: 14 linked / 2 without kit (MC121, MC122); User mode hides the admin pages.
- [x] **R3.4** Removed (user choice 2026-11-16): `Editor\` (TiaTopologyEditor), `CatalogAdmin\` (TiaCatalogAdmin),
      the user's `Catalog.bat` / `Topology.bat`, and the console text menu with its menu-only helpers.
      New CLI for the menu functions that had none: `--project-info`, `--network-tree`, `--new-tia-project`;
      without arguments the engine prints a command summary. README rewritten for TIAO; CLI.md, build.bat
      and the console csproj updated. **Kept** (user choice): the old `AppPaths` defaults
      (`imports\`, `exports\`, `catalog\`) used by the legacy document commands.
      For R4: `publish.bat` / installer still package only the engine, and `run_app.bat` (and the
      generated one in the package) now only shows the command summary.

#### R4 - Packaging (was E4)
- [x] Installer (user choices 2026-11-16: **self-contained** TIAO, install to **Program Files\TIAO Engineering**).
      `publish.bat`: engine Release + `dotnet publish Tiao -r win-x64 --self-contained` →
      `dist\TIAO_<date>\` (TIAO.exe + .NET 10 at the root, engine in `engine\` with the installed
      appsettings, `fix_allowlist.bat` for `engine\`, README, CLI.md), ZIP and MSI. MSI: product
      "TIAO Engineering", same UpgradeCode (replaces the old TiaOpennessApp MSI), 64-bit Program Files,
      Start-menu shortcut to TIAO.exe, AllowList registered for `engine\TiaOpennessApp.exe`; only .NET
      Framework 4.8 is required on the target. First package: MSI 58 MB, folder 158 MB.
- [x] Engine: TIAO commands no longer create the old `imports\`/`exports\`/`catalog\` folders (only the
      legacy commands do); missing files/folders end with `ERROR` + exit 1 instead of a crash
      (e.g. `--catalog-verify` on a missing folder). Console csproj excludes `dist\` (the package's
      .NET 10 facade `mscorlib.dll` broke the net48 build).
- Tested: package built; packaged engine runs (`--paths`, `--program-info` with SQLite); packaged TIAO
  starts and finds `engine\`. MSI installed and used by the user (2026-11-16).
- [x] Microsoft.Data.Sqlite 10.0.15 (fixes NU1903 on e_sqlite3 2.1.6); `run_app.bat` removed; new
      catalog key `0f8b44fc7a07ea3e` embedded (the old key's packages must be republished).
- [x] **Gate:** end-to-end: TIA → .db → TIA for hardware and program; new project from kits → generated
      TIA project compiles. Passed by user test 2026-11-16 ("tot funciona bé").

### Open points
- ~~How Admin mode is detected~~ → valid private catalog key configured (R3.3).
- ~~Final app name~~ → TIAO Engineering (TIAO.exe).
- ~~Whether a hardware `.db` and its `ProgramBlocks.db` should be linked as one "project"~~ → **decided
  2026-12-14 (option 2): `project.json` manifest** per project folder, written by the write commands
  (`--project-manifest` to refresh by hand); `--generate-program` refuses PLCs missing from the project's
  hardware. Projects page shows "Program link" and "Catalog" columns (2026-12-14, checked by screenshot on a copy).

---

## B - Program-block catalog (proposed 2026-11-17)

Goal: the administrator approves reusable program blocks the same way as hardware kits, and
engineers add them to a project's program knowing they are the approved version.

### Decisions
- **Approved element = block package** (user choice): one or more root blocks (FB/FC) plus every
  block they need, as one unit (e.g. the control FB of a SEW drive with its UDTs and sub-FBs).
- Packages are built from a project's program folder (`<P>\Program`, from `--extract-program`), not
  directly from TIA: the XML is the SimaticML that TIA exported, unchanged.
- Stored in the catalog source (same `Catalog.db`, new tables) with the XML files under
  `<source>.files\blocks\<package>\`; publishing copies and signs them with the rest of the package,
  so a changed XML breaks the signature.

### Dependency analysis (no TIA needed)
From the SimaticML of each block (checked on MyProject: 1173 calls, 1581 typed members):
- `<CallInfo Name=… BlockType="FB|FC">` → called FB/FC;
- `Datatype="&quot;X&quot;"` → UDT, or FB used as multi-instance;
- `<Instance Scope="GlobalVariable">` / `InstanceOfName` → instance DB → its FB;
- `<Access Scope="GlobalVariable">` first component → global DB (if a DB of the program) or PLC tag;
- system types and instructions (`TON_TIME`, `GET`…) are not blocks of the program: ignored.
PLC tags and global DBs used by a package are listed as **external requirements** (not copied).

### Phases
#### B1 - Dependency analyzer
- [x] `BlockDependencyService` (Core): dependency graph of a program folder, closure of a set of
      root blocks, missing references, external requirements. Also classified: system constants
      (hardware identifiers `MC120~UM1_PD`, from `GlobalConstant` not in a tag table) and instance DBs
      of system instructions (`<Part Name="ESTOP1"><Instance Scope="GlobalVariable">`, not exported).
- [x] CLI `--block-deps <P|ProgramBlocks.db> <block>[,<block>…] [--device] [--with-db] [--tree]`.
      Checked 2026-11-17 on MyProject: 212 elements (FB/FC/OB/GlobalDB/UDT) as roots, 0 unresolved
      names; e.g. FB_AE_SYSTEM_FLT → 5 members (FB_CP, FB_ALARMS, FC_TIME_FUNCTIONS,
      UDT_GENERAL_FLT_V2), global DBs AE_PP/CP1_FLTs, instance DBs CP1/CP2, 3 tags.
- **Gate:** closure of a real FB of MyProject matches what TIA needs (checked by the user).

#### B2 - Packages in the catalog
- [x] Catalog schema v3: `block_packages` (package_id, name, version, definition_json) — the
      definition (`BlockPackageDefinition`: roots, members with file + SHA-256 + role, requirements) is
      JSON like the kits. XML in `<source>.files\block-packages\<id>\` (hidden from the Files tab),
      written next to the old folder and swapped in. `BlockPackageService` (Core): FromProgram, Save,
      Delete, CheckFiles, NextVersion. Publish refuses a source whose package XML differ from the
      definition; `ApprovedCatalog.Load` checks them again and exposes `BlockPackages`.
- [x] Admin: Catalog › Blocks tab (list, details, members, requirements, XML check; name and
      description editable) and "New block package" window (program + PLC, root blocks with filter,
      global DBs to include as checkboxes, live preview of members and requirements, id/name/version).
      "New version…" preselects the roots and included DBs and proposes the next version.
- [x] CLI `--block-package-add`, `--block-package-list`, `--block-package-delete`.
- Tested 2026-11-17 on a copy of the catalog: package AE_SYSTEM_FLT (5 members, then 6 with
  CP1_FLTs), versions 1.0→1.3, publish + verify with a test key OK, a changed XML is reported by
  `--block-package-list` (source) and makes the approved catalog invalid. Note: catalog schema v3
  cannot be opened by older TIAO builds (install the new one on admin PCs).
- **Gate:** package published, signature verified, a changed XML is detected.

#### B3 - Use in projects
- [x] `BlockPackageInstallService` (Core): Plan (preview) + Apply. Package XML copied from the
      approved catalog into `<P>\Program`, origin recorded in `ProgramBlocks.db` (schema v2:
      package_id, package_version, package_sha256; v1 still read). Program rebuilt next to the old
      one and swapped in (`Program.bak`). Then `--generate-program` as today.
- [x] Comparison by content (`SimaticMlCompare`): two exports of a block never have the same bytes
      (`DocumentInfo/Created`), so `DocumentInfo` and the block number are ignored; "same code" also
      ignores titles/comments (a project without the translations). Same → Unchanged/Adopt; same code
      or older version of the package → Update; different code → Conflict (`--replace` overrides).
      Re-extraction keeps the origin of blocks whose content did not change.
- [x] Numbers: original kept when free, else next free number written into the copied XML + warning.
      Requirements the program lacks (global DBs, instance DBs, tags, constants) listed as NEEDS.
- [x] CLI `--add-block-package` (`--device`, `--group`, `--replace`, `--dry-run`); `--program-info`
      shows the packages. TIAO: "Add block package…" on the Program page (preview of the plan).
      The Program page is admin-only (R3), so users cannot add packages yet (→ B4).
- Fix found on the way: `CatalogDatabase.Open` "upgraded" a ProgramBlocks.db chosen as catalog source
  into a catalog (same user_version numbers); now refused (no `types` table), and
  `ProgramDbService.Read` explains how to recover (extract again).
- Tested 2026-11-17 on copies (TEMPLATE program + test catalog v9.1): IO_REMOTE → Update (same code,
  texts), re-run → Unchanged; AE_SYSTEM_FLT → 3 real conflicts (other library version), with
  `--replace` OK; new program with `--group`; FB4 taken → FB5 in the XML; CSV round trip keeps
  origins, a changed FC loses it.
- [x] Generation creates the missing global instance DBs of the imported blocks (2026-11-19): project
      FBs via `CreateInstanceDB`; TON/TOF/TP/TONR/CTU/CTD/CTUD as `IEC_TIMER`/`IEC_xCOUNTER` DBs
      written exactly as TIA exports them (a wrong synthetic system DB makes TIA Portal crash); other
      system instructions (e.g. GETIO) reported. Program → template's only PLC when the names differ.
      Checked on the TEMPLATE hardware: 135 + 32 (F) DBs created, compile errors 9239 → 1971 (tags).
- [x] Tag tables in packages (user decision 2026-11-19): the administrator ticks, per table, the tag
      tables that go into the package (whole table; PLC data types of its tags follow). CLI
      `--with-tags=<table>[,…]` on `--block-deps`/`--block-package-add`; "New block package" lists
      global DBs and tag tables. Adding a package warns about tags already in another table of the
      program (TIA refuses duplicates). Tables not included stay requirements.
- [x] Module names kept exactly as in TIA on extraction (user decision 2026-11-20): the program's
      hardware constants (`25PN~25PN_10`, `PN71~UM1_BD`) are built from them. Module name validation
      = TIA's rule (1–128 characters, no control characters).
- [x] **Gate:** package added to a template program, generated in TIA and compiles. Passed
      2026-11-20: TEMPLATE hardware extracted and regenerated with the catalog GSD AML, package
      `_OB_PRINCIPAL` + 7 global DBs + 3 tag tables generated on it: 148 blocks imported, 0 compile
      errors (8 warnings). The user's TEMPLATE was changed so GETIO is a multi-instance of `FB_J00`
      passed to `DC_IN` as InOut (system-instruction single-instance DBs are not created).

#### B4 - Program editor (decided 2026-12-15)
Decisions (user): (1) build (a) per-device instances first, then (b) calls in OBs; (2) users compose a
program from the approved catalog's blocks, the administrator decides which elements are authorised
packages; (3) adding a kit to a project adds all its associated block packages automatically.

Steps (each with its own gate):
- [x] **B4.1 Kits bring their packages** (catalog): `KitDefinition.BlockPackageIds`; the admin Kit
      detail lets the administrator pick approved packages; publish validates they exist in the
      same catalog version. Done 2026-12-15: CLI `--kit-set-packages` tested on a scratch catalog
      (unknown id refused, valid id saved, `none` clears); Kits page screenshot checked (checkbox list).
- [ ] **B4.2 Users compose from the catalog**: Program page visible in User mode (read-only catalog
      packages, signature checked); "Add block package" installs into the project's ProgramBlocks.db;
      adding a kit in the editor installs its packages automatically (device → PLC program).
- [ ] **B4.3 Instances per device** (a): a package can declare an instance DB with `{DEVICE}`; the
      project creates one per device with the device name (generation, like today's instance DBs).
- [ ] **B4.4 Calls in OBs** (b): per device, choose which OB calls which FB with which instance;
      written into the generated OB XML.
- **Gate:** a project built from kits gets its blocks automatically, generates in TIA and compiles.

### Decisions (user, 2026-11-17)
- **Instance DBs are not in the package**: each project creates its own from the FB (program
  generation does it, 2026-11-19).
- **Tag tables** (2026-11-19): like global DBs, the administrator chooses per table whether it goes
  into the package (whole) or stays a requirement.
- **Global DBs** the package reads/writes: the administrator chooses, per DB, whether it goes into
  the package or stays an external requirement.
- **Block numbers**: the original number is kept when free; on a conflict the block is imported with
  automatic numbering and a warning.

---

## X - Electrical-engineering workbook import (2026-11-23)

Goal: turn the hardware workbook of the electrical-engineering department (its own format, not the
TIAO CSVs) into a project hardware database, then generate a correct TIA hardware project from it.
CLI: `--import-engineering` (see CLI.md 23e). Code: `Core/Services/EngineeringExcelReader.cs`,
`Core/Services/MoviCControllerProfiles.cs`.

### Workbook format (all workbooks share it)
- **Station sheets** (AE82, 82PUP, 82C1_DC…): optional `CPU` block (name, MLFB, one `DIRECCIÓN` /
  `MASCARA` / `GATEWAY` group per interface, subnet name in column I); `CABECERA` row with the head
  MLFB and, below, the cabinet name and the station IP; `TARJETA n` rows with the card and BaseUnit
  MLFBs; `BYTE` / `BYTE IN` / `BYTE OUT` rows with the start bytes; signal rows (E/S, bit, address,
  symbol, @PLC, label `<octet><area><byte>.<bit>`, description).
- **MOTORS**: one row per drive (`V/F-SERVO` name, `MODELO`, `TARJETA BUS` = controller + axis).
- **SEW COM**: controller names (`CABECERA n` + name) and the cable order of the axes.
- Cached formula values are read (the workbook has external links); `.xls` must be saved as `.xlsx`.

### Decisions
- **Names (user, 2026-11-25)**: stations `PN<last IP octet>` (`PN03`), as in the TEMPLATE; head
  module = device name; cards `<device>_<n>` in slot n; PN name `pn03`; tag table = device name;
  CPU interfaces as in the TEMPLATE (`PROFINET interface_1/_2`, PN name
  `<cpu>.profinet-interface_n`); SEW controllers named as in SEW COM (`122PN`, IP .122 on the CPU
  field subnet).
- **Bundles (user)**: `6ES7155-6AA0x-0BN0` = IM 155-6PN ST `6AU0x` + server module `6PA00` (slot
  after the last card, `Server module_1`) + BA 2xRJ45 `6AR00`. AA01/AA02 contents assumed by
  analogy. More bundles: `--bundles=<file>`.
- **Drives (user)**: MDX90A = 8 PD words, MCX91A = 5; axes whose model contains `CSB` get a
  PROFIsafe module. Controller layouts are learned from the reference AML (UHX25: safety slots 1-8,
  UHX45: 1-16, UHX65: 1-24; PD module and PROFIsafe module types differ).
- **Axis addresses (user, 2026-11-25)**: process data from byte 800, PROFIsafe modules from byte 500,
  in SEW COM order, input = output start, skipping ranges in use (`--axis-start`, `--safety-start`,
  `tia` = left to TIA).
- **Module sizes (user, 2026-11-25)**: the address length is the module's real size (from the
  reference AML); the workbook gives only the start. Overlaps are errors.
- **Checks**: E/S vs address, label vs address, address inside the card's bytes, duplicate
  symbols / addresses / IPs, IP in the CPU subnet, consecutive cards, first ET200SP card on a light
  BaseUnit, SEW COM cable order. Errors → nothing is written.

### Generator fixes found with it (2026-11-25)
- GSD device copied in the golden AML keeps only the modules the new device has (a MOVI-C
  controller copied from MC122 no longer brings its axis modules).
- ET 200eco station type without identifier is created through its head module's identifier.
- PROFIsafe modules whose output address is read-only (coupled to the input): checked after the
  input is set.
- Address phase A2 moves any address in a target range unless it belongs to a module of the
  documents already at its value (a drive module at I541 was skipped before).
- PN device name: `PnDeviceNameAutoGeneration` is switched off before writing `PnDeviceName`.

### Result
ENGINYERIA.xlsx (CPU82, PN03, PN10 ET200eco, PN25, 122PN UHX65 with 23 axes, 123PN UHX25 with 7)
→ 0 errors → TIA: 6 devices, 104 modules plugged, 174 addresses, 412 tags, 0 errors; re-extraction:
addresses and tags equal to the workbook. The 4 SEW module types were added to the admin catalog
source (to be published).

### Extensions (2026-11-26 … 2026-12-02)
- [x] **Tag names** `I_` / `Q_` prefix (user rule); tag extraction module ranges fixed (bits vs bytes). `fa6b45f`
- [x] **Catalog tag templates** (catalog schema v4: `tag_templates`, `plc_types`; project db v4
      `plc_types`): every module of a type gets its tags (`{NAME}`, `{DEVICE}`, offset, elementary type
      or PLC data type); the PLC data types are imported into the PLC before the tags. SEW PD and
      PROFIsafe templates loaded into the admin catalog. CLI `--catalog-set-tag-templates`,
      `--catalog-tag-templates`, `--catalog-delete-tag-templates`. Verified in TIA (6 UDTs, 532 tags,
      extracted = generated). `572f799`
- [x] **Header-row modules**: other order numbers on the station header row (server module, BusAdapter)
      are added like bundle parts. `007c1f6`
- [x] **Robots from catalog kits**: a sheet naming a catalog kit (`R-30iB Plus A05B-2600-S536`) is a
      device of that kit; IP from `DIRECCIÓN`; GSD modules from the catalog GSD library (DIO1, DIO2,
      REC). `007c1f6`
- [x] **Robot signals (user decision 2026-12-01: one tag per signal, no UDT)**: `PROFINET <byte>`
      fixes the kit modules (contiguous, I = Q); INPUT side = PLC %Q, OUTPUT side = PLC %I; bits as
      Bool (`Q_RB1_DI17`, `I_RB1_DO33`), groups as Int (`Q_RB1_GI4` %QW). 273 tags per robot. `555e7b8`
- [x] **ET200eco IO-Link ports**: rows `I100..102` + `IO-Link <n>` → address of `Port_<n>` of
      `4 IO-L` (length = TIA port size, 3 bytes); a Word tag at the first byte (user choice; same as
      the manual project). `d4a9b65`
- [x] **ET200SP potential groups**: the card's BaseUnit is stored per module (project db v5
      `modules.base_unit`, `BaseUnit` column in Modules.csv) and written to TIA's `BaseUnit` attribute,
      from which TIA sets `PotentialGroup` (light = new group). `--extract-hardware` reads it back
      (round trip 42/42). `bc648f9`
- [x] **TIAO › Catalog › Tag templates** tab: templates per type (editable grid), CSV import /
      export, PLC data types with their users, import from a folder, delete unused. `2e9055f`

Result 2026-12-02: ENGINYERIA.xlsx → 0 errors → TIA (ENG16): 8 devices, 104 modules plugged with
their BaseUnits, 190 addresses, 6 PLC data types, 1082 tags, 0 errors.

**Gate passed 2026-12-14** (user test, all seven steps: check only, negative cases refused with nothing
written, import counts, generation into an empty TIA project with 0 errors, round trip, idempotent
re-run, regression).

### Open
- The approved catalog's GSD devices AML must contain every MOVI-C controller model used (it is
  the default reference AML and the generation golden of imported projects): set it again from the
  TEMPLATE's AML (*Catalog › Files › GSD devices AML…*) and publish.
- IO-Link ports: only input ports, at TIA's default port size; the port mode / IO-Link device is
  not configured.
- Validation warns "module '4 IO-L' not in Modules" for the built-in IO-Link module (harmless).
- Unused PLC data types `UDT_ROBOT_IN/OUT` are still in the admin catalog (*Delete unused*), then
  publish.

TIAO: *Hardware › Import an electrical-engineering workbook* (Import / Check only), 2026-11-25.
Real module sizes (user, 2026-11-25): the catalog GSD AML has only GSD devices, so for the real size
of Siemens cards the TEMPLATE's golden AML is given as *Reference AML* (sizes are not stored in the
catalog).

---

## Change log

| Date | Phase | Change |
|------|-------|--------|
| 2026-09-14 | - | Document created from the roadmap. |
| 2026-09-14 | P0 | CsvHelper+ClosedXML packages, unified `OutputPath`, `Import` section, folders, build OK, AllowList registered. Approved. |
| 2026-09-14 | F1 | `Models/Generation/*` models (6 classes) without TIA. Build OK. Approved. |
| 2026-09-14 | F2 | `CatalogService`, menu 4 + CLI `--gen-catalog-from-export`, initial seeding of 6 entries, idempotent merge. Approved. |
| 2026-09-14 | F3 | `IGenerationReader`, `CsvGenerationReader`, `ExcelGenerationReader`, `ExcelTemplateGenerator`, CLI `--generate-template`/`--csv-to-xlsx`/`--verify-readers`, AE82 sample docs, malformed input detected. CSV==XLSX identical (0 errors). Approved. |
| 2026-09-14 | F4 | Validator + dry-run started. |
| 2026-09-14 | F4 | `ValidationService` + `ValidationReport`/`ValidationIssue`; CLI `--validate-docs`; rules names/uniqueness/IP/mask/slots/catalog/folder; good docs 0 errors, bad docs 11 errors (all expected). Approved. |
| 2026-09-14 | P5 | `DevicesGenerationService` + CLI `--gen-devices-sandbox`; firmware suffix required in identifiers (discovered via `--dump-type-id`); `Identifier` column added to the catalog; real test OK (2 created, correct types) + idempotent re-run (0 created). Approved. |
| 2026-09-15 | P6 | `ModulesGenerationService` (PlugNew/CanPlugNew, per-slot idempotency); `--plug-diagnose` and `--export-project`; `PositionNumber` in the export; real AE82 slots (IM@0, DQ@1, DI@2, Server@3) -> docs fixed; real test 3 plugged OK + idempotent re-run. Approved. |
| 2026-09-15 | P7 | `SubnetsGenerationService` + `--dump-subnets`; exact typeIdentifier confirmed: `System:Subnet.Ethernet` (not "PN/IE"; PROFIBUS -> `System:Subnet.Profibus`); subnet `FIELD BUS` created in sandbox; re-run idempotent (0 created, 1 already existed). Approved. |
| 2026-09-15 | P8 | `InterfacesGenerationService` + `--dump-interfaces`; write attrs confirmed: Node `Address` / `SubnetMask` + `node.ConnectToSubnet(subnet)`; `PnDeviceName` read-only on Node in V21 (auto-naming kept, matches AE82); sandbox matches AE82 (172.16.82.2/.3 @ FIELD BUS, 172.16.0.82 disconnected, masks set); re-run idempotent (3 skipped, 0 errors). Approved. |
| 2026-09-15 | P9 | `TopologyDiffService` + `TopologyDiffItem/Report`; CLI `--generate-project` (full pipeline: parse→validate→generate→Save→export→diff) and `--diff-topology` (offline); menu principal opció 3; real test PASSED: 2 devices/7 modules/3 interfaces/1 subnet compared, 0 differences, 5 explained (naming dels documents); artifacts `exports/sandbox_network_devices.json` + `exports/topology_diff.json`. Approved. |
| 2026-09-15 | P9 | Ajust de menús: `0. Exit` del menú de projecte torna al menú principal; el menú principal fa bucle i `0. Sortir` finalitza l'aplicació. Approved. |
| 2026-09-15 | P9 | Generació sense auto-comparació: es treu la comparació del flux interactiu i de `--generate-project` (es manté `--diff-topology` per comparar 2 projectes en el futur). Approved. |
| 2026-09-16 | D1 | Export de documents (Propuesta 3, inversa de `--export-project`): `--export-docs <project|exportJson> [outDocsDir] [catalogCsv]`; `DocsExportService`; `NetworkInterfaceInfo` ampliat amb `SubnetMask`/`PnDeviceName`; test offline PASSED des de `real_network_devices.json` (2/6/1/3, 0 TypeKeys faltants). |
| 2026-09-16 | D1 | Ajusts `--export-docs`: noms de mòdul GSD sanititzats (`BA 2xRJ45`→`BA2xRJ45`) per passar la validació de noms TIA; màscara per defecte `/24` quan hi ha IP; `imports\docs` adoptat amb els docs generats des de l'AE82 real. |
| 2026-09-16 | D1 | Round-trip real amb TIA PASSED: `--generate-project` des de `imports\docs` → AE82_New (2 devices, 3 mòduls plugueats, 1 subnet, 3 interfícies; 0 errors) + `--diff-topology` real vs sandbox: 0 diferències dures, 3 explicades (naming). Approved. |
| 2026-09-16 | P5 | Pipeline amb dades completes d'AE82 (imports\Devices/Modules/Subnets/Interfaces.csv, 15 dispositius): **Siemens OK** (CPU21 + ETH03/04/05 ET200SP, 65 mòduls plugueats, 2 subxarxes). `Identifier` del catàleg omplert amb els TypeIdentifier reals de TIA via `--dump-type-id` sobre TEST_TIAO (`GSD:.../D`, `OrderNumber:.../Vfw`). |
| 2026-09-16 | GSD | **Limitació detectada**: els 11 dispositius GSD de tercers (SEW UFRXXB ×3, DFE MDX61B+DFE32B ×7, FANUC ×1) NO es poden crear via `CreateWithItem` (Openness) amb cap error de codi: TIA retorna `Necessary license 'gsdml-...xml' is missing` tant en mode headless com en attach. Es confirmen **creables des de la GUI de TIA** (test TEST_TIAO_2: SEW + FANUC inserits i compilats sense error). Conclusió: restricció de llicències GSD aplicada per TIA a la via API; no és un defecte del pipeline. Els GSD s'afegiran manualment des de la GUI. |
| 2026-09-17 | D1 | Commit `Generación CSV/Excel, validación y nuevos servicios`: afegit `--roundtrip-test <srcProject> <workDir> <targetDir> <projectName> [catalogSeed]` (obrir font → generar catàleg i 4 CSVs → generació completa → re-export → `TopologyDiff` contra la font; gaps GSD classificats com a coneguts; exit code PASS/FAIL). Menú principal consolidat (1. Obrir / 2. Crear / 3. Generar / 0. Sortir) amb submenú de projecte que inclou l'opció 4 "Generate Catalog → Catalog.csv". |
| 2026-09-18 | D2 | Working tree: els valors teclejats al menú (rutes/noms) es persisteixen a `appsettings.json` (`ReadAndRememberValue`/`PersistAppSettings`); el bucle del menú recupera errors amb "Press any key to continue" sense tancar l'aplicació; fallada de connexió amb missatge clar i sortida. CLI.md actualitzat amb `--roundtrip-test`, signatura ampliada de `--generate-project` (targetDirectory/projectName) i arg `[knownGapsJson]` de `--diff-topology`. |
| 2026-09-18 | D2 | Config keys: la clau històrica `OutputPath` (P0) queda substituïda per la secció `Export:*` (`DocsPath`, `DevicesPath`, `ModulesPath`, `SubnetsPath`, `InterfacesPath`, `CatalogPath`, `TemplatePath`) usada per `--export-docs`, `--dump-*` i la resolució de catàleg. Es manté `Import:*` per als documents d'entrada. |
| 2026-09-21 | D3 | **I/O tags**: `TagsExportService.ExportIoTags` + `IoTags.csv` (5è/6è document), `IoTagSpec`, `TagsGenerationService` (recrea taules i tags idempotent), `--dump-tags`, pas `I/O TAG GENERATION` al pipeline; `CsvGenerationWriter` i `--export-docs` ampliats. Test real: 650 tags exportats de TEST_TIAO i re-exportats idèntics al generat. |
| 2026-09-21 | D3 | **Mapa d'adreces de maquinari I/Q**: `TagsExportService.ExportModuleAddresses` + `ModuleAddresses.csv`, `ModuleAddressSpec`, `ModuleAddressesGenerationService`, comparativa `HwAddr` al roundtrip; `--export-docs` i `--generate-project` ampliats. TIA auto-assigna adreces denses en crear maquinari, cal re-assignar `Address.StartAddress` als valors manuals/esparsos de la font. |
| 2026-09-21 | D3 | **Fix conflictes "address already in use"**: l'espai d'adreces I/Q és **global** (compartit entre ETH03/04/05). Resolució en 3 fases: (A) aparcar pendents en zona alta trobada per *probe*, (A2) aparcar qualsevol altra adreça del projecte que ocupi un rang objectiu, (B) assignar valors finals. Requereix desar+reobrir el projecte abans del pas HW (`RunFullGenerationPipeline`) perquè TIA materialitzi les adreces. Verificat a TIA: ETH03/04/05 coincideixen amb la font; 74 adreces aplicades, 60 errors (GSD). |
| 2026-09-21 | D3 | **Roundtrip PASS**: `run_roundtrip.bat` → `HwAddr: 60 discrepàncies` (= 60 GSD no creables, 0 errors ETH), `Tags: 650 re-exportats (font 650)`, `Devices: 0 errors durs`, `Subnets: 0`. Resultat: `Automation\result\result.ap21`. |
| 2026-09-22 | GSD/CAx | **Gate CAx superat**: la via `CaxProvider.Import(.aml, RetainTiaDevice)` importa els dispositius GSD **sense** la llicència `gsdml` (PoC `--gsd-cax-poc`: export del projecte sencer → import en sandbox → submòdul `06 process data words` + adreces `I/Q 816..911` correctes; `State=Warning, Errors=0`). L'export per dispositiu llança `NullReferenceException` a V21 → només projecte sencer; extensió `.aml` (no `.amlx`). |
| 2026-09-22 | D4 | **Integració golden AML (Fase 2)**: nou `--export-cax-project <projectPath> <outAml>`; el round-trip exporta `workDir\golden.aml` al PAS 1-3; `RunFullGenerationPipeline` rep `[goldenAml]` (opcional); si el catàleg té entrades `Identifier` prefix `GSD:` → `GsdCaxImportService.ImportGoldenAndKeep` (import `RetainTiaDevice` + conserva només els dispositius del document, `Device.Delete()` la resta) abans de DEVICE GENERATION. Finders de dispositius de 5 serveis ampliats a grups (`DevicesAndNetworksService.FindDeviceByName` recursiu) perquè els GSD importats (que poden caure en grups) es trobin i es saltin. Build 0 errors / 0 warnings. Pendent: execució del round-trip elevat per validar. |
| 2026-09-22 | D4 | **Roundtrip amb golden validat a TIA (run_roundtrip_golden.bat)**: `CAX GOLDEN IMPORT` conserva els 11 GSD (MC120/UM*/MC121/122/ROBOT1); `Devices: 0 GSD coneguts (0 errors)` — **gaps de llicència ELIMINATS**; `HwAddr: 0 errors, 134/134` (abans 60 discrepàncies GSD); `Modules: 0 errors`; `Tags: 650 creats`; `RESULTAT: PASS`. Golden AML 1.6 MB (`exports\roundtrip\golden.aml`). Bug detectat al bucle d'esborrat (objectes `Device` invalidats per TIA després del primer `Delete` → "disposed object"; CPU21 esborrada + ETH03-05 romanien com a importats) → fixat re-buscant cada dispositiu per nom abans d'esborrar i aïllant errors per dispositiu. |
| 2026-09-22 | D4 | **Fix del bucle d'esborrat validat a TIA (font `TEST\TEST.ap21`, 5 dispositius)**: `CAX GOLDEN IMPORT` OK → conserva `UM6A_PR` (GSD), **esborra CPU21/ETH03/04/05** → `[CREATE]` regenerats pel pipeline + `[EXISTS] UM6A_PR`. `Modules: 65 plugged/8 skipped/0 errors`; `Interfaces: 6 connected/0 errors`; `HwAddr: 76 aplicades, re-export 76/76, 0 errors`; `Tags: 662/662`; `Topology: 0 dures/1 explicada (naming root UM6A_PR)`. **RESULTAT: PASS**. Fase 1+2 (via CAx golden per crear els GSD) completada: gaps de llicència GSD eliminats. |
| 2026-09-22 | D4 | **Warnings del Validator netejades (GSD-aware)**: `ValidationService.IsGsdDevice(TypeKey)` (entrada de catàleg amb `Identifier` prefix `GSD:`); (1) l'advertència "Mòdul no present a Modules.csv" ja no es dispara per a submòduls interns de dispositius GSD (p. ex. `06 process data words`), (2) l'advertència "TypeKey '...' és un Root del catàleg" es suprimeix quan el dispositiu és GSD (root de l'estació vs. TypeKey de l'artefacte, p. ex. `UM6A_PR` = `UFRXXBV17` vs `MDX61BDFE32BV14`), (3) text del warning de "dispositiu no present" simplificat (ja no depèn de la llicència). Validat a TIA: `Result: 0 warning(s)` (el run es va aturar per l'error de slot de la font nova, veure fila següent). |
| 2026-09-22 | D4 | **Font TEST amb dispositiu GSD renombrat (`UM6A_PR_1` / item `UM6B_PR`)**: el nou dispositiu copiat exportava DOS files slot 0 (item estació `UM6B_PR` + root auto `MDX61B+DFE32B V1.4`, mateix OrderNumber) perquè el dedupe de `DocsExportService` només treia la fila `Name == DeviceName` → ERROR de col·lisió de slot. Fix: dedupe generalitzat per (slot + OrderNumber) preferint l'item auto-anomenat (`Name == TypeName`), més `ValidateSlots` GSD-aware (col·lisió en dispositius GSD no bloqueja: l'estructura real ve de l'import golden). Build 0/0. |
| 2026-09-22 | D4 | **Roundtrip final validat a TIA (font `TEST\TEST.ap21` amb 7 dispositius: UM6A_PR, UM6B_PR, MC120 GSD)**: VALIDATION `0 error(s), 0 warning(s)` (abans 3 warnings + error de slot); golden import OK → conservats els 3 GSD, esborrats CPU21/ETH03-05 i regenerats; `Devices: 0 errors/0 gaps`; `Modules/Subnets/Interf.: 0 errors`; `Tags: 722/722`; `HwAddr: 88/88, 0 errors`; `Topology: 0 dures, 3 explicades`; **RESULTAT: PASS** (exit 0). **Abast completat**: via CAx golden integrada al pipeline + warnings del Validator netejades. |
| 2026-09-22 | D4 | **Golden AML al menú interactiu**: l'opció `3. Generate project from documents` ara resol el golden abans de generar: (a) si hi ha projecte obert a la connexió (menú 1) l'exporta automàticament a `%TEMP%\golden_menu_<name>_<time>.aml` (via `CaxTransferService.ExportProject`) i tanca el projecte abans d'obrir el sandbox; (b) si no, prompt "Golden AML path (buit = sense importar GSD)" persistent a la nova clau `Import:GoldenAmlPath` (helper `ReadOptionalValue`). `TiaConnection.HasOpenProject` nou per detectar el projecte obert. Build 0 errors / 0 warnings. |
| 2026-11-18 | H | **GSD sense referència i adreces de GSD**: (1) les estacions GSD on cap item té order number (SEW DFE12B de GSDML V1.0, MOVI-C UHX25 MC120) quedaven fora de Devices (`sense mòdul root detectable`); ara s'identifiquen pel cap `GSD:.../DAP/...` i el seu TypeName de TIA (`MDX61BDFE12B`, `UHX25-NV50`). (2) Adreces: el mòdul es busca també pel nom sanejat (`M_4Ports_1` = item `4Ports_1` del golden) i el submòdul a tot el dispositiu (IO-Link IFM, encoder SICK); la fase A2 revisa tots els dispositius (també grups/sense grup) i compara rangs sencers en bytes (Length és en bits). TEMPLATE a TIA: extracció 16 dispositius (abans 9), 0 avisos; generació `122/122 adreces`, 382 tags, 0 errors; re-extracció: 122/122 adreces iguals (diferències només de longitud CM IO-Link i noms d'interfície del PLC, ja conegudes). |
| 2026-11-18 | H | **Kits: comparació i firmware**: `KitMatcher` compara les interfícies per subxarxa + sistema IO (el nom depèn de l'idioma de TIA o d'un canvi de nom: "Interfaz PROFINET" / "PROFINET interface" / "CAMPO") i el mòdul cap (CPU, IM, DAP: tipus = tipus de l'estació) per slot + tipus, no pel nom; firmware "V1,7" = "V1.7". L'extracció llegeix el firmware de l'equip a TIA (`FirmwareVersion`) i només si no en té l'agafa de l'identificador del catàleg, i només si sembla una versió (abans "16O" d'un GSD). TEMPLATE contra el catàleg aprovat V1.0.4: Robot1/Robot2 enllaçats; queden diferències reals (PLC V3.1 vs kit V3.0, IM155 V6.2 vs V4.2, rangs F-DI, CM 4xIO-Link, UFR amb 03 process data words) i 9 equips de tipus sense kit. Fix també a TIAO New kit: ofereix afegir al catàleg els tipus del projecte que hi falten. |
| 2026-11-25 | X | **Importació del full d'enginyeria elèctrica** (`--import-engineering`): estacions ET200SP/ET200eco, CPU i interfícies, controladors SEW MOVI-C amb eixos i mòduls PROFIsafe (perfils apresos de l'AML de referència), bundles IM, adreces dels eixos (PD des de 800, F des de 500), mida real dels mòduls, comprovacions amb `full!cel·la`. Correccions del generador: còpia GSD sense mòduls aliens, ET200eco pel cap, F-DQ amb Q acoblada, fase A2, nom PN. ENGINYERIA.xlsx → 0 errors → TIA: 6 dispositius, 104 mòduls, 174 adreces, 412 tags, 0 errors; re-extracció igual al full. 4 tipus SEW afegits al catàleg font. |
| 2026-11-25 | X | **TIAO: botó d'importació del full d'enginyeria** (*Hardware › Import an electrical-engineering workbook*: full, nom de projecte, AML de referència, inici de les adreces dels eixos; *Import workbook* / *Check only*; CSV a `<P>\Csv`). Prova completa amb el catàleg 1.0.5 (AML GSD nou amb UHX65) i sense AML de la TEMPLATE: importació 0 errors, generació a TIA 174 adreces / 412 tags / 0 errors. **Catàleg base d'`--extract-hardware`**: accepta també la base de dades de hardware d'un projecte (abans petava amb `no such table: types` després de tota la feina a TIA) i es llegeix abans d'obrir TIA. |
| 2026-11-27 | X | **Plantilles de tags al catàleg** (esquema v4 `tag_templates` + `plc_types`; db de projecte v4): tags per tipus de mòdul amb `{NAME}`/`{DEVICE}` i tipus PLC importats abans dels tags; CLI `--catalog-set-tag-templates` / `--catalog-tag-templates` / `--catalog-delete-tag-templates`; prefixos `I_`/`Q_`. Verificat a TIA (6 UDT, 532 tags). |
| 2026-11-30 | X | **Mòduls de la fila de capçalera i robots des de kits del catàleg**: mòdul servidor a la Q1 de l'estació; full de robot = dispositiu del kit (IP de `DIRECCIÓN`, mòduls GSD DIO1/DIO2/REC de la biblioteca GSD del catàleg). Verificat a TIA. |
| 2026-12-02 | X | **Senyals dels robots** (un tag per senyal amb descripció, decisió de l'usuari): `PROFINET <byte>` fixa els mòduls; Bool per bit, Int per grup; 273 tags per robot. **Ports IO-Link ET200eco**: adreça de `Port_n` del full + tag Word. **Grups de potencial ET200SP**: BaseUnit per mòdul (db v5), escrita a TIA i llegida en extreure. Verificat a TIA (ENG16: 1082 tags, 0 errors). |
| 2026-12-02 | X | **TIAO › Catalog › Tag templates**: graella de plantilles per tipus, importació/exportació CSV, tipus PLC amb qui els fa servir, importació des de carpeta i esborrat dels no usats. |
