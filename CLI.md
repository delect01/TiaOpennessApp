# TiaOpennessApp — Comandes CLI

Document de referència de totes les comandes CLI de `TiaOpennessApp`.

L'executable és el motor de TIAO Engineering (`TIAO.exe`) i accepta arguments a la
línia d'ordres: el primer argument és el comandament. Sense arguments mostra un resum
de les comandes (el menú interactiu de consola s'ha retirat; el substitueix TIAO).

## Invocació bàsica

```
TiaOpennessApp.exe <command> [arguments...]
```

Tots els comandaments es poden escriure en majúscules o minúscules (el primer
argument es normalitza amb `ToLowerInvariant`).

### Execució local (dev)

```powershell
dotnet run -- <command> [arguments...]
```

---

## Comandaments disponibles

| Comandament | Descripció curta |
|-------------|------------------|
| `--gen-catalog-from-export` | Genera/fusiona candidates de catàleg des d'una exportació JSON |
| `--generate-template` | Genera la plantilla XLSX buida des del catàleg |
| `--csv-to-xlsx` | Converteix els CSV de documents a un XLSX |
| `--xlsx-to-csv` | Converteix un XLSX als CSV de documents |
| `--verify-readers` | Verifica que els lectors CSV i XLSX produeixen el mateix document |
| `--validate-docs` | Valida els documents contra el catàleg (sense tocar TIA) |
| `--generate-project` | Pipeline complet de generació (sense auto-comparació opcional) |
| `--diff-topology` | Compara dues topologies exportades (JSON) |
| `--dump-type-id` | Mostra els `TypeIdentifier` dels dispositius d'un projecte |
| `--plug-diagnose` | Diagnòstic de connexió (plug) de mòduls a un rack |
| `--export-docs` | Genera els CSV de documents des d'un projecte o exportació |
| `--export-blocks` | Exporta els blocs de programa (OB/FB/FC/DB) a XML SimaticML + `Blocks.csv` |
| `--generate-blocks` | Importa els blocs de `Blocks.csv` en un clon d'un projecte plantilla |
| `--dump-blocks` | Mostra l'inventari de blocs de programa d'un projecte (diagnòstic) |
| `--dump-subnets` | Mostra les xarxes (subnets) d'un projecte |
| `--dump-interfaces` | Mostra les interfícies de xarxa d'un projecte |
| `--export-cax-project` | Exporta un projecte sencer a un fitxer CAx/AML (golden) |
| `--import-db` | Importa els CSV (`imports/` + catàleg) a una base de dades SQLite |
| `--db-to-csv` | Regenera els CSV (documents + catàleg) des de la base de dades SQLite |
| `--db-info` | Mostra la versió i el contingut de la base de dades i l'actualitza a l'esquema actual |
| `--catalog-keygen` | (Administrador) Crea el parell de claus per signar el catàleg aprovat |
| `--catalog-publish` | (Administrador) Publica una versió signada del catàleg aprovat a la carpeta de xarxa |
| `--catalog-verify` | Comprova la signatura i la integritat d'un catàleg aprovat |
| `--check-project-db` | Comprova un `project.db` contra el catàleg aprovat i el valida, sense TIA |
| `--generate-project-db` | Genera el projecte TIA des d'un `project.db` aprovat i vàlid |
| `--create-project` | Crea una carpeta de projecte (`project.db` + `blocks\`, `types\`, `tags\`) a partir d'una exportació |
| `--catalog-source-init` | (Administrador) Crea la base de dades font del catàleg (tipus + kits) |
| `--kit-from-device` | (Administrador) Crea un kit a partir d'un dispositiu d'un projecte |
| `--kit-list` | Mostra els kits d'una base de dades font o d'un catàleg aprovat |
| `--assign-kits` | Enllaça els dispositius d'un `project.db` amb els seus kits aprovats |
| `--paths` | Mostra l'arrel de dades TIAO, el catàleg i els projectes; amb `--create` crea les carpetes |
| `--set-data-root` | Canvia l'arrel de dades TIAO (`--default` = `Documents\TIAO`) |
| `--set-approved-catalog` | Desa la carpeta del catàleg aprovat a la configuració compartida |
| `--migrate-layout` | Mou les dades de l'organització anterior a carpetes de projecte (`<P>\Hardware`, `<P>\Program`, `<P>\Csv`) |
| `--extract-hardware` | Extreu dispositius, mòduls, xarxes, adreces I/Q i I/O tags d'un projecte TIA a `<P>\Hardware\<P>.db` (+ golden `<P>.aml`) |
| `--generate-hardware` | Genera el projecte de hardware TIA des de `<P>\Hardware\<P>.db` |
| `--extract-catalog` | Afegeix els tipus de hardware d'un projecte TIA a `Catalog\<C>.db` |
| `--hardware-to-csv` | Converteix `<P>\Hardware\<P>.db` als CSV a `<P>\Csv\` |
| `--csv-to-hardware` | Converteix una carpeta de CSV a `<P>\Hardware\<P>.db` |
| `--import-engineering` | Llegeix el full Excel d'enginyeria elèctrica, n'informa dels errors (`full!cel·la`) i, si no n'hi ha, escriu `<P>\Hardware\<P>.db` |
| `--extract-program` | Extreu blocs, UDT i taules de variables d'un projecte TIA a `<P>\Program\` (`ProgramBlocks.db` + XML) |
| `--generate-program` | Importa el programa de `<P>\Program\` en una còpia d'un projecte plantilla |
| `--program-info` | Mostra l'estructura de `ProgramBlocks.db` i comprova els XML |
| `--program-to-csv` | Converteix `<P>\Program\` a `<P>\Csv\` (`Blocks.csv` + XML) |
| `--csv-to-program` | Converteix una carpeta `Blocks.csv` + XML a `<P>\Program\` |
| `--block-deps` | Dependències d'un o més blocs (el paquet de blocs que formarien), sense TIA |
| `--block-package-add` | Crea (o en fa una versió nova) un paquet de blocs al catàleg font a partir del programa d'un projecte |
| `--block-package-list` | Llista els paquets de blocs d'un catàleg font o d'un catàleg aprovat (comprova els XML) |
| `--block-package-delete` | Esborra un paquet de blocs del catàleg font |
| `--add-block-package` | Afegeix un paquet de blocs aprovat al programa d'un projecte (`<P>\Program`) |
| `--add-kit` | Afegeix a un `project.db` una còpia d'un kit aprovat (adreces I/Q i tags automàtics) |
| `--project-info` | Mostra les dades d'un projecte TIA (nom, versió, ruta, dispositius) |
| `--network-tree` | Mostra l'arbre de dispositius i interfícies de xarxa d'un projecte TIA |
| `--new-tia-project` | Crea un projecte TIA buit (`<directori>\<nom>`) |

> **Golden AML**: es pot obtenir amb `--export-cax-project`, o el desa `--extract-hardware` a `<P>\Hardware\<P>.aml`.

---

## 1. `--gen-catalog-from-export`

Genera candidates de catàleg des d'un JSON d'exportació de dispositius i les
fusiona amb el catàleg existent.

```
TiaOpennessApp --gen-catalog-from-export <exportJson> [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `<exportJson>` | Fitxer JSON amb la llista de `NetworkDeviceInfo` |
| `[catalogCsv]` | Catàleg destí. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |

**Sortida**: missatge amb el nombre d'entrades existents, candidates i afegides.

---

## 2. `--generate-template`

Genera la plantilla XLSX **preomplerta** amb el contingut dels CSV de documents
del directori (incloent-hi `IoTags.csv` i `ModuleAddresses.csv` si existeixen),
amb els desplegables del catàleg a les columnes corresponents.

```
TiaOpennessApp --generate-template <outXlsx> [docsDir] [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `<outXlsx>` | Ruta del fitxer XLSX de sortida |
| `[docsDir]` | Directori amb els CSV (`Devices.csv`, `Modules.csv`, `Subnets.csv`, `Interfaces.csv`, `IoTags.csv`, `ModuleAddresses.csv`). Per defecte: `Import:DocsPath` |
| `[catalogCsv]` | Catàleg font. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |

**Nota**: si el parseig CSV té errors, no es genera la plantilla. `IoTags.csv` i
`ModuleAddresses.csv` són opcionals (si no existeixen surten avisos i les
fullses corresponents queden buides).

---

## 3. `--csv-to-xlsx`

Converteix els CSV de documents (`Devices.csv`, `Modules.csv`, `Subnets.csv`,
`Interfaces.csv` d'un directori) a un XLSX.

```
TiaOpennessApp --csv-to-xlsx <docsDir> <outXlsx> [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `<docsDir>` | Directori amb els fitxers CSV (es busquen els 4 noms fixos) |
| `<outXlsx>` | Ruta del XLSX de sortida |
| `[catalogCsv]` | Catàleg. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |

**Nota**: si el parseig CSV té errors, no es genera el XLSX.

---

## 4. `--xlsx-to-csv`

Operació inversa de `--csv-to-xlsx`: llegeix un XLSX de documents i genera els
6 fitxers CSV (`Devices.csv`, `Modules.csv`, `Subnets.csv`, `Interfaces.csv`,
`IoTags.csv`, `ModuleAddresses.csv`) en un directori de sortida.

```
TiaOpennessApp --xlsx-to-csv <inXlsx> <outDocsDir>
```

| Argument | Descripció |
|----------|------------|
| `<inXlsx>` | Ruta del XLSX d'entrada |
| `<outDocsDir>` | Directori on es desaran els CSV (el directori `Devices.csv`, `Modules.csv`, `Subnets.csv`, `Interfaces.csv`, `IoTags.csv`, `ModuleAddresses.csv`) |

**Nota**: si el parseig XLSX té errors, no es generen els CSV. El directori de
sortida es crea si no existeix.

---

## 5. `--verify-readers`

Comprova que el lector CSV i el lector XLSX generen exactament el mateix
`GenerationDocument` (comparació de JSON serialitzat).

```
TiaOpennessApp --verify-readers <docsDir> <xlsx>
```

| Argument | Descripció |
|----------|------------|
| `<docsDir>` | Directori amb els CSV |
| `<xlsx>` | Ruta del XLSX a comparar |

**Sortida**: estat de parseig de CSV i XLSX, i conclusió `identical` / `DIFFERENT`.

---

## 6. `--validate-docs`

Valida els documents contra el catàleg **sense obrir TIA Portal** i mostra les
operacions planificades. Opcionalment valida la carpeta de destinació del
projecte.

```
TiaOpennessApp --validate-docs <docsDir> [catalogCsv] [projectFolder]
```

| Argument | Descripció |
|----------|------------|
| `<docsDir>` | Directori amb els CSV |
| `[catalogCsv]` | Catàleg. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |
| `[projectFolder]` | Carpetes de destinació del projecte a validar (opcional) |

**Sortida**: seccions `PLANNED OPERATIONS` i `VALIDATION REPORT`, i un
resum `error(s)/warning(s)` amb estat `OK` o `NOT READY`.

---

## 8. `--generate-project`

Executa el **pipeline complet**:
parsejar → validar → generar dispositius/mòduls/subnets/interfícies al projecte
sandbox → aplicar el **mapa d'adreces de maquinari** (`ModuleAddresses.csv`) →
generar les **taules i tags d'I/O** (`IoTags.csv`) → desar.

```
TiaOpennessApp --generate-project <docsDir> [catalogCsv] [targetDirectory] [projectName] [goldenAml]
```

| Argument | Descripció |
|----------|------------|
| `<docsDir>` | Directori amb els CSV |
| `[catalogCsv]` | Catàleg. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |
| `[targetDirectory]` | Directori destí del projecte. Per defecte: `TiaPortal:NewProjectPath` |
| `[projectName]` | Nom del projecte. Per defecte: `TiaPortal:NewProjectName` |
| `[goldenAml]` | Fitxer CAx/AML "golden" (export del projecte sencer). Si el catàleg té entrades GSD (`Identifier` comença per `GSD:`), s'importa amb `RetainTiaDevice` i es conserven només els dispositius del document (s'esborren la resta) abans de generar la resta del projecte. Sense aquest fitxer, els dispositius GSD es crearien amb `CreateWithItem` (error de llicència `gsdml`). |

**Requisits**: si no es passen `[targetDirectory]`/`[projectName]`, els keys
`TiaPortal:NewProjectPath`/`NewProjectName` han d'estar configurats a `appsettings.json`.

**Nota**: connecta a TIA Portal en mode headless.

---

## 10. `--diff-topology`

Compara dues topologies exportades (JSON amb llista de `NetworkDeviceInfo`).
Opcionalment admet un fitxer JSON amb la llista de noms de dispositius que es
tracten com a *gaps coneguts* (p. ex. dispositius GSD sense llicència) i no
compten com a diferències.

```
TiaOpennessApp --diff-topology <expectedJson> <actualJson> [knownGapsJson]
```

| Argument | Descripció |
|----------|------------|
| `<expectedJson>` | Topologia esperada (JSON) |
| `<actualJson>` | Topologia actual (JSON) |
| `[knownGapsJson]` | JSON amb llista de noms de dispositius a ignorar (opcional) |

**Sortida**: comparativa de dispositius, mòduls, interfícies i subnets, amb
resum `PASSED` / `NOT PASSED`.

---

## 11. `--dump-type-id`

Obre un projecte en mode headless i mostra els `TypeIdentifier` de tots els
dispositius.

```
TiaOpennessApp --dump-type-id <projectPath>
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Ruta al projecte `.ap21` |

---

## 12. `--plug-diagnose`

Diagnostica la connexió de mòduls al bastidor `ET200SP_01` / interfície `PN03`
funamenta en el llistat d'identificadors del catàleg.

```
TiaOpennessApp --plug-diagnose <projectPath> [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Ruta al projecte `.ap21` |
| `[catalogCsv]` | Catàleg. Obligatori si no hi ha `Import:CatalogPath` a appsettings.json |

**Nota**: els identificadors amb `Identifier` no buit del catàleg s'usen com a
referència de plug.

---

## 13. `--export-docs`

Genera els **documents d'entrada** (`Devices.csv`, `Modules.csv`, `Subnets.csv`,
`Interfaces.csv`, `IoTags.csv`, `ModuleAddresses.csv`) a partir d'un projecte
real (o d'una exportació JSON prèvia). Els CSV surten amb les columnes de
`GenerationColumns` i llestos per a `--generate-project`.

```
TiaOpennessApp --export-docs <projectPath|exportJson> [outDocsDir] [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `<projectPath\|exportJson>` | Projecte `.ap21` o bé un JSON amb la llista de `NetworkDeviceInfo` |
| `[outDocsDir]` | Directori de sortida. Obligatori si no hi ha `Export:DocsPath` a appsettings.json |
| `[catalogCsv]` | Catàleg per resoldre `TypeKey`. Per defecte: `Import:CatalogPath` |

### Regles de generació

- **Devices**: un per dispositiu; `TypeKey` resolt pel mòdul *root* (CPU/IM)
  contra el catàleg; `Firmware` extret de l'`Identifier` del catàleg quan hi és.
- **Modules**: es salten els ítems amb OrderNumber comodí (rail/rack); el mòdul
  *root* surt amb `Comment=Root`; els bus adapters (slot 127) surten sense slot.
- **Subnets**: subxarxes úniques de les interfícies connectades; tipus `PN/IE`
  o `PROFIBUS` segons la interfície associada.
- **Interfaces**: una fila per interfície; subxarxa buida si no està connectada.
- **IoTags** (`IoTags.csv`): una fila per I/O tag de totes les taules de tags
  dels PLC del projecte (`Device, ModuleName, SubModuleName, TagTable, Name,
  Type, Address, Comment`). Només s'inclouen tags amb adreça de maquinari
  d'entrada/sortida (`%I...`/`%Q...`); els de memòria (`%M`), `%DB` i similars
  es descarten. `ModuleName`/`SubModuleName` s'omplen fent casar l'adreça del
  tag amb els rangs d'adreces dels mòduls (`DeviceItem.Addresses`).
  ⚠️ Els tags només es poden extreure d'un **projecte obert**, no d'un JSON:
  amb font JSON el fitxer surt amb capçalera i buit.
- **ModuleAddresses** (`ModuleAddresses.csv`): una fila per rang d'adreça I/Q de
  cada mòdul/submòdul (`Device, ModuleName, SubModuleName, TypeIdentifier,
  IoType, StartAddress, Length`). Recull el **direccionament manual/espars** de
  la font; `--generate-project` el reaplica al projecte generat
  (`ModuleAddressesGenerationService`). Igual que els tags, només s'extreu d'un
  **projecte obert**; amb font JSON el fitxer surt buit.
- Els `TypeKey` sense entrada al catàleg s'anoten a la consola i s'usen el nom
  tipus com a fallback.

---

## 14. `--dump-subnets`

Obre un projecte i mostra les xarxes (subnets) definides.

```
TiaOpennessApp --dump-subnets <projectPath>
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Ruta al projecte `.ap21` |

---

## 15. `--dump-interfaces`

Obre un projecte i mostra les interfícies de xarxa dels dispositius.

```
TiaOpennessApp --dump-interfaces <projectPath>
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Ruta al projecte `.ap21` |

---

## 16. `--dump-tags`

Obre un projecte i inspecciona la cadena completa d'I/O tags a runtime:
serveis d'enginyeria del dispositiu, `SoftwareContainer.Software`, grups i
taules de tags, i els **atributs reals** de cada tag (noms + valors). Usat per
diagnosticar per què `IoTags.csv` pot sortir buit (per exemple si l'atribut
d'adreça té un nom diferent del previst a la versió instal·lada de TIA).
Acaba executant `ExportIoTags()` per veure quants tags produeix realment.

```
TiaOpennessApp --dump-tags <projectPath>
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Ruta al projecte `.ap21` |

---

## Comandament desconegut

Qualsevol altre valor mostra el missatge de comandaments suportats:

```
Supported: --gen-catalog-from-export | --generate-template | --csv-to-xlsx |
--xlsx-to-csv | --verify-readers | --validate-docs |
--generate-project | --diff-topology | --dump-type-id |
--plug-diagnose | --export-docs | --dump-subnets | --dump-interfaces | --dump-tags |
--export-blocks | --generate-blocks | --dump-blocks | --dump-hw-items |
--export-cax-project | --import-db | --db-to-csv | --db-info |
--catalog-keygen | --catalog-publish | --catalog-verify | --check-project-db |
--generate-project-db | --create-project | --catalog-source-init | --kit-from-device |
--kit-list | --assign-kits | --add-kit
```

---

## 18. `--export-cax-project`

Exporta un projecte sencer a un fitxer CAx **`.aml`** (`CaxProvider.Export(Project,
...)`). És la mateixa via que fa servir el round-trip per generar el **golden AML**
que després es reimporta per crear els dispositius GSD.

```
TiaOpennessApp --export-cax-project <projectPath> <outAml> [logFile]
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Projecte `.ap21` a exportar |
| `<outAml>` | Ruta del fitxer `.aml` de sortida |
| `[logFile]` | Fitxer de log de l'export. Per defecte: `<outAml>.log` |

> **Nota**: l'export torna `false` per projectes amb dispositius GSD tot i generar
> el `.aml` correctament; valideu per existència/grandària del fitxer.

---

## 19. `--import-db`

Crea (o sobreescriu) una base de dades **SQLite** a partir dels CSV de documents
i del catàleg, amb taules normalitzades, claus foranes i vistes. No connecta a
TIA Portal.

```
TiaOpennessApp --import-db [dbPath] [importsDir]
```

| Argument | Descripció |
|----------|------------|
| `[dbPath]` | Fitxer SQLite de sortida. Per defecte: `<directori del .exe>\tia_topology.db` |
| `[importsDir]` | Directori amb `Devices.csv`, `Modules.csv`, `Subnets.csv`, `Interfaces.csv`, `ModuleAddresses.csv` i `IoTags.csv`. Obligatori si no hi ha `Import:DocsPath` a appsettings.json |

El catàleg es resol a `<pare de importsDir>\catalog\Catalog.csv` o, si no hi és,
a `<directori del .exe>\catalog\Catalog.csv`.

**Taules**: `catalog`, `devices`, `subnets`, `modules`, `interfaces`,
`module_addresses`, `io_tags`.

**Relacions**:
- `devices.type_key` i `modules.type_key` són `NOT NULL` i han d'existir a
  `catalog.type_key` (també es rebutja una clau buida o només espais).
- `modules.device`, `interfaces.device`, `module_addresses.device` i
  `io_tags.device`/`io_tags.io_device` han d'existir a `devices.device_name`.
- `interfaces.subnet` és opcional, però si hi és ha d'existir a `subnets.name`.
- Totes les FK són `ON UPDATE CASCADE ON DELETE RESTRICT`. A més, hi ha triggers
  `BEFORE INSERT/UPDATE/DELETE` per a cada relació, de manera que les regles es
  compleixen encara que la connexió tingui `PRAGMA foreign_keys=OFF`.

**Files descartades**: si un `TypeKey`, dispositiu o subxarxa no existeix, la fila
s'omet, es mostra un avís `WARN` i l'import continua amb la resta. Els errors
d'E/S o d'esquema provoquen rollback (`Success=false`).

**Vistes**: `vw_device_topology` (dispositius + catàleg + interfícies) i
`vw_io_mapping` (tags units al rang d'adreces del submòdul, filtrat per I/Q).

**Sortida**: nombre de files per taula, avisos de files descartades i, si n'hi
ha, errors.

---

## 20. `--db-to-csv`

Operació inversa de `--import-db`: llegeix la base de dades SQLite i regenera els
6 CSV de documents (a `exports/` per defecte) i `catalog/Catalog.csv`. Els fitxers
es tornen a escriure amb el mateix format (UTF-8 amb BOM per als documents, sense
BOM per al catàleg) i les mateixes capçaleres i ordre de columnes.

```
TiaOpennessApp --db-to-csv [dbPath] [outDocsDir] [catalogCsv]
```

| Argument | Descripció |
|----------|------------|
| `[dbPath]` | Fitxer SQLite d'origen. Per defecte: `<directori del .exe>\tia_topology.db` |
| `[outDocsDir]` | Directori dels 6 CSV. Obligatori si no hi ha `Export:DocsPath` a appsettings.json |
| `[catalogCsv]` | Catàleg de sortida. Si no es dona: `Export:CatalogPath` d'appsettings.json, o `catalog\Catalog.csv` a la carpeta pare de `outDocsDir`; si cap dels dos existeix, l'ordre falla |

**Sortida**: nombre de files per fitxer i, si n'hi ha, errors.

Amb l'esquema v2 també s'escriu `Blocks.csv` (la llista de blocs de programa), si
la base de dades en té.

---

## 20b. `--db-info`

Obre una base de dades de projecte, la porta a l'esquema actual si és més antiga
(p. ex. v1 → v2) i mostra la versió, les dades del projecte (`project_info`) i el
nombre de files de cada taula.

```
TiaOpennessApp --db-info [dbPath]
```

| Argument | Descripció |
|----------|------------|
| `[dbPath]` | Fitxer SQLite. Per defecte: el mateix que `--import-db` |

**Esquema v2**: afegeix `project_info`, `blocks` (importat de `Blocks.csv` si
existeix) i regles d'unicitat: una IP i un nom PROFINET per subxarxa, i un nom
d'I/O tag per PLC. Una importació que les incompleix es desfà sencera i indica el
fitxer i la fila.

---

## 20c. Catàleg aprovat: `--catalog-keygen`, `--catalog-publish`, `--catalog-verify`

El catàleg aprovat és una carpeta `catalog-vNN\` a la carpeta de xarxa, signada per
l'administrador. Conté `catalog.db` (tipus aprovats), els fitxers aprovats
(plantilles, blocs), `manifest.json` (SHA-256 de cada fitxer) i `catalog.sig`
(signatura RSA del manifest). `current.txt`, a l'arrel, indica la versió vigent.

```
TiaOpennessApp --catalog-keygen <outDir>
TiaOpennessApp --catalog-publish <catalogCsv> <shareRoot> <version> <privateKey> [extraFilesDir]
TiaOpennessApp --catalog-verify <shareRoot|packageDir> [publicKey]
```

| Ordre | Què fa |
|-------|--------|
| `--catalog-keygen` | Crea `catalog-private-key.json` i `catalog-public-key.json`. La privada es queda als PC d'administrador (mai al repositori; `.gitignore` la ignora). La pública es copia a `Core\Security\catalog-public-key.json` i es recompila. No sobreescriu claus existents. |
| `--catalog-publish` | Crea `shareRoot\catalog-v<version>` amb els tipus del CSV i el contingut de `extraFilesDir`, el signa i actualitza `current.txt`. No sobreescriu una versió existent. |
| `--catalog-verify` | Comprova la signatura amb la clau pública indicada o, si no se n'indica cap, amb la que porta l'aplicació. Detecta fitxers modificats, eliminats o afegits. Codi de sortida 0 = vàlid, 1 = no vàlid. |

---

## 20d. `--check-project-db` i `--generate-project-db`

Generen (o només comproven) un projecte a partir d'un `project.db` (esquema v2) en
lloc dels CSV.

```
TiaOpennessApp --check-project-db <project.db> <approvedCatalogRoot>
TiaOpennessApp --generate-project-db <project.db> <approvedCatalogRoot> <targetDirectory> <projectName> [goldenAml]
```

Passos:

1. Llegeix `project.db` (si és v1, cal actualitzar-lo abans amb `--db-info`).
2. Carrega el catàleg aprovat (la versió que indica el projecte o, si no n'indica
   cap, la de `current.txt`) i en comprova la signatura amb la clau que porta
   l'aplicació.
3. **Comprovació d'aprovació**: tots els tipus de dispositiu i de mòdul han de ser
   al catàleg aprovat, els dispositius han de ser tipus d'estació, i la referència
   i l'identificador de tipus del projecte han de coincidir amb els aprovats.
4. Validació normal, feta amb els tipus **aprovats** (no amb la còpia del projecte).
5. Només `--generate-project-db`: genera el projecte TIA amb el mateix procés que
   `--generate-project`.

Si alguna comprovació falla, s'atura i en mostra els motius (codi de sortida 1).
L'opció `--public-key=<fitxer>` substitueix la clau de l'aplicació; només per a
proves, i **només amb `--check-project-db`**. `--generate-project-db` la rebutja:
per generar només es confia en la clau que porta l'aplicació (si no, qualsevol podria
signar el seu propi catàleg "aprovat").

---

## 20e. `--create-project`

Crea una carpeta de projecte autosuficient a partir d'una exportació (els CSV i les
carpetes `blocks\`, `types\` i `tags\`):

```
<carpeta de projecte>\project.db            dades + llista de blocs (esquema v2)
<carpeta de projecte>\blocks\ types\ tags\  XML de blocs, tipus i taules de variables
```

```
TiaOpennessApp --create-project <exportsDir> <projectFolder> [approvedCatalogRoot]
```

- La carpeta de destí ha d'estar buida (o no existir) i no pot ser dins de l'exportació.
- Comprova que cada bloc de la llista té el seu XML dins la carpeta.
- Amb `[approvedCatalogRoot]`, comprova el projecte contra el catàleg aprovat i, si
  és aprovat, hi desa la versió del catàleg; les comprovacions posteriors fan servir
  aquesta versió.
- Si la importació falla, no deixa cap carpeta a mitges.

Després: `--generate-project-db <projectFolder>\project.db <approvedCatalogRoot> …`.

---

## 20f. Kits: `--catalog-source-init`, `--kit-from-device`, `--kit-list`

L'administrador manté una **base de dades font del catàleg** (`catalog-source.db`) amb
els tipus aprovats i els **kits**. `--catalog-publish` la signa i la publica com a
`catalog.db` d'una nova versió.

```
TiaOpennessApp --catalog-source-init <catalogSource.db> [catalogCsv]
TiaOpennessApp --kit-from-device <catalogSource.db> <exportsDir|project.db> <device[,device...]> <kitId> [--name="..."] [--no-tags] [--modular]
TiaOpennessApp --kit-list <catalogSource.db|approvedCatalogRoot>
TiaOpennessApp --catalog-publish <catalogSource.db> <shareRoot> <version> <privateKey> [extraFilesDir]
TiaOpennessApp --assign-kits <project.db> <approvedCatalogRoot>
```

| Ordre | Què fa |
|-------|--------|
| `--catalog-source-init` | Crea (o obre) la base de dades font i hi afegeix/actualitza els tipus d'un `Catalog.csv`. |
| `--kit-from-device` | Crea un kit a partir d'un dispositiu d'un projecte: tipus i firmware, mòduls i slots, interfícies (subxarxa i IO system, sense IP ni nom PROFINET), longitud de les adreces I/Q i, si no s'indica `--no-tags`, els seus I/O tags com a plantilles. El nom del dispositiu es canvia per `{DEVICE}` (p. ex. `ETH05_1` → `{DEVICE}_1`). Avisa si hi ha tags sense el nom del dispositiu (es repetirien a cada còpia). |
| `--kit-list` | Mostra els kits de la base de dades font o del catàleg aprovat publicat. |
| `--assign-kits` | Enllaça cada dispositiu d'un `project.db` amb el kit aprovat que li correspon (si en coincideix exactament un). Per als que no, en mostra el motiu o les diferències amb el kit més proper. |

**Dos tipus de kit:**

- **Fix** (p. ex. variador SEW, robot, CPU): totes les còpies són idèntiques.
- **Modular** (`--modular`, p. ex. estacions ET200SP, passarel·les SEW UFR): el kit fixa el
  capçal (mòduls sense slot o al slot 0, interfície, subxarxa, IO system) i llista els
  **mòduls permesos**. Cada còpia pot portar els mòduls que vulgui d'aquesta llista. Amb
  diversos dispositius d'exemple (`ETH03,ETH04,ETH05`) s'hi recullen tots els tipus que fan
  servir.

Un kit fixa la **longitud** de cada rang I/Q; l'adreça d'inici de cada còpia és la
primera lliure de l'IO system. Els blocs de programa encara no formen part dels kits.

**Fitxers aprovats** (plantilles TIA, biblioteca de blocs, altres documents): es guarden a
la carpeta `<font>.files\templates`, `\blocks` i `\other`, al costat de la base de dades font
(p. ex. `catalog-source.files\` per a `catalog-source.db`). Es gestionen a la pestanya *Files*
de la pàgina *Catalog* de TIAO. `--catalog-publish <font>.db …` els copia i els signa a cada versió.

**Comprovació d'aprovació amb kits:** si el catàleg té kits, cada dispositiu ha d'estar
enllaçat a un kit aprovat (columna `KitId` de `Devices.csv` / `devices.kit_id`) i coincidir-hi
en els camps bloquejats: tipus, firmware, mòduls i slots, interfícies (subxarxa i IO system) i
longitud dels rangs I/Q. La IP, el nom PROFINET, les adreces d'inici i els tags són lliures.
`--create-project` fa l'enllaç automàticament.

### Afegir una còpia d'un kit: `--add-kit`

```
TiaOpennessApp --add-kit <project.db> <approvedCatalogRoot> <kitId> <deviceName> <ip>
               [--pn=<nomProfinet>] [--comment=...] [--group=...] [--plc=<PLC>]
               [--module=<opció>:<nomMòdul>:<slot>]...
```

L'usuari només dona els camps lliures (nom, IP, nom PROFINET, comentari); la resta surt
del kit. En una sola transacció (tot o res) crea:

- el dispositiu enllaçat al kit, els mòduls fixos i, en kits modulars, els escollits amb
  `--module` (p. ex. `--module=DI16X24VDCST:{DEVICE}_1:1`; per a submòduls GSD sense slot,
  `--module="06 process data words:UM9A_PR"`);
- la interfície amb la subxarxa i l'IO system del kit (i el número d'IO system del projecte);
- els rangs I/Q a la **primera adreça lliure** de l'IO system (mateix inici per a I i Q d'un
  submòdul);
- els tags de les plantilles del kit, al PLC que ja té els I/O tags (o el de `--plc`).

Rebutja un nom, una IP o un nom PROFINET repetits, un kit inexistent, un mòdul no permès, un
slot repetit o fora del rang, i mòduls en un kit fix. El nom PROFINET per defecte és el nom
del dispositiu en minúscules.

---

## 21. `--export-blocks`

Exporta els **blocs de programa** (OB, FB, FC, DB globals i d'instància) de tots
els PLC del projecte a fitxers XML SimaticML i escriu el manifest `Blocks.csv` al
directori de documents.

```
TiaOpennessApp --export-blocks <projectPath> <outDocsDir> [deviceFilter]
```

| Argument | Descripció |
|----------|------------|
| `<projectPath>` | Projecte `.ap21` d'origen (s'obre en mode headless) |
| `<outDocsDir>` | Directori de documents on es crea `Blocks.csv` i la carpeta `blocks/` |
| `[deviceFilter]` | Limita l'export als dispositius PLC que coincideixin amb aquest nom |

**Estructura de sortida**:

- `Blocks.csv`: una fila per bloc exportat, amb les columnes `Device, GroupPath,
  Kind, Name, Namespace, Number, AutoNumber, BlockType, ProgrammingLanguage,
  MemoryLayout, Title, Comment, SourceFile`.
- `blocks/<Device>/<grup>/<subgrup>/<Nom>.xml`: el codi complet del bloc
  (`ExportOptions.WithDefaults`). `SourceFile` hi apunta amb una ruta relativa
  que sempre fa servir `/`. Els noms es netegen de caràcters no vàlids i, si dos
  blocs coincideixen, s'afegeix un sufix numèric.
- `GroupPath` és la ruta del grup d'usuari separada per `/`; buit = arrel.
- **Tipus de dades PLC (UDT)**: s'exporten a `types/<Device>/<grup>/<Nom>.xml`
  i surten primer a `Blocks.csv` amb `Kind=Type` i `BlockType=UDT`. Els blocs en
  depenen, i sense ells la importació dels FB/DB que els fan servir falla.
- **Taules de variables PLC** (tots els tags, no només I/O, i les constants
  d'usuari): s'exporten a `tags/<Device>/<grup>/<Taula>.xml` amb
  `Kind=TagTable`. El codi fa servir tags de memòria (`%M`), constants, etc.,
  i sense ells hi ha errors d'importació (p. ex. `OPEN DB [MW12]`) i de compilació.
- **System blocks**: dels grups de sistema (p. ex. *Program resources*) només
  s'exporten els **DB** (instància única de `TON`, `R_TRIG`...: `IEC_Timer_0_DB`),
  amb `GroupPath = [System]/<grup>`. En importar van al mateix grup de sistema si
  existeix al template, o a l'arrel de *Program blocks*. Els FB/FC de sistema els
  afegeix TIA en compilar.
- Les **constants de sistema** (`Local~PROFINET_IO-System`, HW IDs...) no
  s'exporten: TIA les genera del maquinari. Perquè coincideixin, el nom de l'IO
  system es copia a `Interfaces.csv` (`MasterIOSystem`) amb el seu número
  (`MasterIOSystemNumber`, p. ex. 100/101). El número identifica cada IO system
  quan n'hi ha diversos amb el mateix nom (una CPU amb dues interfícies
  controladores): cada IO device es connecta al del seu número.

**Regles**:

- Els blocs **know-how protected** no es poden exportar: es compten com a
  `skipped` i es llisten com a avís.
- Un error en un bloc no atura l'export: s'esborra el fitxer parcial, s'anota un
  `BLOCK WARN` i es continua amb la resta.

**Sortida**: `Blocks exported: N, skipped: N, errors: N`, els avisos i el camí del
manifest.

---

## 22. `--generate-blocks`

Clona un **projecte plantilla** (que ja conté el maquinari: PLC, mòduls, xarxes)
i hi importa els blocs de `Blocks.csv`. Està pensat per encadenar-se amb
`--export-blocks` o amb un projecte generat per `--generate-project`.

```
TiaOpennessApp --generate-blocks <templateProject> <docsDir> <targetDir> <projectName> [--override] [--no-compile]
```

| Argument | Descripció |
|----------|------------|
| `<templateProject>` | Projecte `.ap21` plantilla. **No es modifica**: se'n desa una còpia amb `SaveAs` |
| `<docsDir>` | Directori de documents amb `Blocks.csv` i la carpeta `blocks/` |
| `<targetDir>` | Carpeta pare del projecte nou |
| `<projectName>` | Nom del projecte nou; es crea `<targetDir>\<projectName>` |
| `--override` | Reimporta (`ImportOptions.Override`) els blocs que ja existeixen al template. Sense aquesta opció se salten (`SKIPPED`) |
| `--no-compile` | No compila el software PLC després d'importar |

**Flux**:

1. Llegeix i valida els documents de `<docsDir>` (vegeu els requisits més avall).
2. Comprova que `<targetDir>\<projectName>` no existeix o és buida.
3. Obre la plantilla, la desa com a `<targetDir>\<projectName>` i obre el clon.
4. Importa primer els UDT (`Kind=Type`), després les taules de variables
   (`Kind=TagTable`; **sempre se sobreescriuen**, perquè les del template només
   tenen els I/O tags generats) i després els blocs (`GlobalDB` → `FC` → `FB` →
   `InstanceDB` → `OB` → la resta). Els blocs de seguretat (`F_FBD`, `F_DB`...)
   se salten: els genera TIA amb el grup de runtime F. Els grups es creen si cal. Cada
   fase es fa **per passades**: el que falla es torna a provar a la passada
   següent, fins que una passada no n'importa cap més (`Passada N: X importats,
   Y pendents`). Així es resolen les dependències UDT→UDT, FB→FB
   (multiinstància) i InstanceDB→FB sense dependre de l'ordre de `Blocks.csv`.
   Cada intent es reintenta una vegada amb `SkipInactiveCultures`.
5. Compila cada PLC afectat (llevat de `--no-compile`).
6. Desa **sempre** el clon (el template no es toca), indicant `OK` o
   `AMB INCIDÈNCIES (N fallits, M errors de compilació)`, perquè es pugui obrir
   a TIA i revisar-ho.

**Requisits i limitacions**:

- Només cal `Blocks.csv` + `blocks/`: n'hi ha prou amb un directori creat per
  `--export-blocks`. `Devices.csv`, `Modules.csv`, `Subnets.csv` i
  `Interfaces.csv` són opcionals (el maquinari ja és al template); si falten
  surt un avís. Si hi són, es validen com sempre.
- El dispositiu de cada bloc ha d'existir al template i tenir software PLC. Si
  no apareix a `Devices.csv` només surt un avís de validació.
- `GroupPath` no pot començar ni acabar amb `/` ni contenir segments `.`/`..`.
- `Kind` diferent de `Block` encara no s'admet (avís).
- La plantilla no pot estar oberta a la UI de TIA Portal.

**Sortida**: una línia per bloc (`IMPORTED`, `OVERRIDDEN`, `SKIPPED`, `FAILED`),
el resultat de compilació (`COMPILE state=... errors=... warnings=...`) i el camí
del projecte desat.

---

## 23. `--dump-blocks`

Diagnòstic: obre un projecte i llista tots els blocs de programa (dispositiu,
grup, nom, número, tipus, llenguatge, layout, protecció, títol i comentari)
sense escriure cap fitxer.

```
TiaOpennessApp --dump-blocks <projectPath> [deviceFilter]
```

---

## 23b. Carpetes de dades TIAO: `--paths`, `--set-data-root`, `--set-approved-catalog`

Organització de dades de l'app unificada (ROADMAP secció R). L'arrel per defecte
és `%USERPROFILE%\Documents\TIAO`:

```
TIAO\
  Catalog\       <Catàleg>.db (+ <Catàleg>.files\)      comú a tots els projectes
  <Projecte>\
    Hardware\    <Projecte>.db (+ <Projecte>.aml golden)
    Program\     ProgramBlocks.db + blocks\ types\ tags\
    Csv\         *.csv
```

`Catalog` no es pot fer servir com a nom de projecte.

```
TiaOpennessApp --paths [--create]
TiaOpennessApp --set-data-root <carpeta>|--default
TiaOpennessApp --set-approved-catalog <carpeta>|--default
TiaOpennessApp --migrate-layout [--dry-run]
```

`--paths` també llista els projectes de l'arrel. `--migrate-layout` mou les dades de
l'organització anterior (`Hardware\<P>.db`, `Program\<P>\`, `Csv\<P>\` a l'arrel) a les
carpetes de projecte; no sobreescriu res (el que ja existeix es llista com a `SKIPPED`)
i esborra les carpetes velles si queden buides. `--dry-run` només mostra què faria.

L'arrel es resol en aquest ordre: variable d'entorn `TIAO_ROOT`, valor `DataRoot`
de la configuració compartida (`--set-data-root`) i, si no n'hi ha, `Documents\TIAO`.
La configuració compartida per la GUI i el motor és a `%AppData%\TIAO\settings.json`;
la variable `TIAO_SETTINGS` permet fer servir un altre fitxer.

---

## 23c. Hardware i catàleg en .db: `--extract-hardware`, `--generate-hardware`, `--extract-catalog`, `--hardware-to-csv`, `--csv-to-hardware`

On s'espera `<P>` es pot posar el nom del projecte (`AE82` → `AE82\Hardware\AE82.db`)
o la ruta d'un `.db`. Codis de sortida: 0 correcte, 1 error, 2 ús incorrecte.

```
TiaOpennessApp --extract-hardware <projecte.ap21> [--name=<P>] [--catalog=<catàleg.db|Catalog.csv>] [--no-golden]
TiaOpennessApp --generate-hardware <P|hardware.db> <directoriDestí> [nomProjecte] [--golden=<aml>|--no-golden]
TiaOpennessApp --extract-catalog <projecte.ap21> [<C>|catàleg.db]
TiaOpennessApp --hardware-to-csv <P|hardware.db> [directoriSortida]
TiaOpennessApp --csv-to-hardware <directoriCsv> <P|hardware.db> [--catalog=<Catalog.csv>]
```

- **`--extract-hardware`**: obre el projecte i escriu `<P>\Hardware\<P>.db` (`<P>` = nom
  del `.ap21`, o `--name`). Els tipus de hardware es prenen de `--catalog` (si es
  dona, se'n conserven els noms de tipus) i s'hi afegeixen els que falten. `--catalog`
  pot ser un catàleg `.db` (font o publicat), la base de dades de hardware d'un projecte
  (p. ex. la mateixa `<P>\Hardware\<P>.db`: se'n fan servir els tipus) o un `Catalog.csv`.
  Es llegeix abans d'obrir TIA: si el fitxer no existeix o no té tipus, s'atura de seguida. També
  exporta el projecte a `<P>\Hardware\<P>.aml` (golden CAx), que la generació fa servir
  per recrear els dispositius GSD; `--no-golden` se'l salta. Els blocs de programa
  no s'hi inclouen (van a `Program\`, fase R2).
- **`--generate-hardware`**: genera un projecte TIA nou a `<directoriDestí>\<nomProjecte>`
  (per defecte `<P>`) amb els tipus guardats a la mateixa base de dades. Fa servir
  `<P>\Hardware\<P>.aml` si existeix, o el `--golden` indicat. Si el projecte no en té
  (o està buit), fa servir l'AML de dispositius GSD del catàleg aprovat
  (`gsd/gsd-devices.aml`, vegeu `--catalog-set-gsd-aml`). No comprova el catàleg
  aprovat: és la funció d'administrador (per als usuaris hi ha `--generate-project-db`,
  que també fa servir l'AML GSD del catàleg aprovat si no se'n dona cap).
- Si l'export AML de TIA falla, `--extract-hardware` no deixa un `<P>.aml` buit: l'esborra
  i copia el log de TIA a `<P>.aml.log`.

```
TiaOpennessApp --catalog-set-gsd-aml <source.db> <P|export.aml>
```

- **`--catalog-set-gsd-aml`** (administrador): construeix l'AML de dispositius GSD del
  catàleg a `<source>.files\gsd\gsd-devices.aml` a partir de l'AML d'un projecte. Només
  hi deixa els dispositius GSD (s'esborren la resta, les subxarxes i els enllaços) i els
  reanomena `GSDLIB_<nom>`. Es publica i signa amb el catàleg. La generació clona cada
  dispositiu GSD del projecte des d'un `GSDLIB_` del mateix `TypeIdentifier` i després
  esborra els originals. A TIAO: *Catalog › Files › GSD devices AML…*.
- **`--extract-catalog`**: afegeix a `Catalog\<C>.db` (per defecte `Catalog\Catalog.db`)
  els tipus del projecte que encara no hi són. No modifica tipus existents ni kits.
  És la mateixa base de dades font que fa servir la pàgina *Catalog* de TIAO.
- **`--hardware-to-csv`**: escriu els CSV (`Devices`, `Modules`, `Subnets`, `Interfaces`,
  `ModuleAddresses`, `IoTags`, `Blocks` si n'hi ha, i `Catalog.csv`) a `<P>\Csv\`.
- **`--csv-to-hardware`**: el procés invers. La base de dades nova només substitueix
  l'existent si la importació va bé; l'anterior es conserva com a `<P>.db.bak`.

---

## 23e. Full d'enginyeria elèctrica: `--import-engineering`

```
TiaOpennessApp --import-engineering <full.xlsx> <P|hardware.db>
    [--catalog=<catàleg.db|Catalog.csv>] [--reference-aml=<fitxer.aml>] [--bundles=<fitxer>]
    [--axis-start=<byte|tia>] [--safety-start=<byte|tia>] [--csv=<dir>] [--dry-run]
```

Llegeix el full Excel del departament d'enginyeria elèctrica (format propi, no els CSV de TIAO) i
el converteix en la base de dades de hardware d'un projecte. Després es genera a TIA amb
`--generate-hardware` com qualsevol altre projecte. Vegeu ROADMAP, secció X, per al format del full.

- **Què llegeix**: la CPU i les seves interfícies (pestanya on hi ha el bloc `CPU`); cada estació
  (`CABECERA`): capçal, targetes, adreces inicials i senyals (I/O tags); els controladors SEW
  (pestanyes `MOTORS` i `SEW COM`): un mòdul de dades de procés per eix (MDX90A = 8 paraules,
  MCX91A = 5) i un mòdul PROFIsafe `F-<eix>` per a cada eix amb `CSB`.
- **Plantilles de tags del catàleg**: cada mòdul d'un tipus amb plantilles (vegeu 23f) rep els
  seus tags (p. ex. `UM1_DC_IN` / `F-UM1_DC_IN` dels eixos SEW), a l'inici I/Q del mòdul + offset, i
  els tipus PLC que fan servir es copien a la base de dades del projecte. Un mòdul sense adreça fixa
  (`tia`) no en rep i surt un avís.
- **Noms**: estacions `PN<octet>` (`PN03`), targetes `PN03_<n>` a l'slot n, nom PN `pn03`, taula de
  tags = nom de l'estació; nom de tag = símbol de l'Excel amb el prefix `I_` (entrades `%I`) o `Q_`
  (sortides `%Q`), si no el porta ja; interfícies de la CPU `PROFINET interface_1/_2`; controladors amb el nom
  de SEW COM (`122PN`, IP .122 a la subxarxa de camp de la CPU).
- **`--catalog`**: tipus per resoldre les referències (MLFB): catàleg `.db`, base de dades de
  hardware d'un projecte o `Catalog.csv`. Per defecte, el catàleg aprovat.
- **`--reference-aml`**: AML d'un projecte de referència (la TEMPLATE extreta amb
  `--extract-hardware`). D'aquí s'aprenen la distribució dels controladors MOVI-C (slots de
  seguretat i tipus de mòduls de cada model) i la mida real d'entrada/sortida de cada tipus de
  mòdul. Per defecte, l'AML de dispositius GSD del catàleg aprovat.
- **Bundles**: un codi de compra que agrupa diversos mòduls es desglossa. Ja hi ha
  `6ES7155-6AA00/01/02-0BN0` (IM 155-6PN ST + server module + BA 2xRJ45). Per afegir-ne més,
  `--bundles=<fitxer>` amb una línia per bundle: `bundle; capçal; component; component…`
  (`#` = comentari).
- **Altres referències a la fila de la capçalera** (p. ex. `6ES7193-6PA00-0AA0` a Q1, després de la
  del capçal): es tracten com les parts d'un bundle. El mòdul servidor va a l'slot següent a l'última
  targeta (`Server module_1`), i un BusAdapter va al capçal. També s'accepta l'escriptura `6ES7-193-…`.
- **Dispositius de kits del catàleg (robots)**: una pestanya sense estacions que, a les primeres
  files, té el nom d'un kit (p. ex. `R-30iB Plus A05B-2600-S536`) és un dispositiu d'aquest kit. El
  nom és la cel·la de l'esquerra (`RB1`); la IP surt d'una fila `DIRECCIÓN:` seguida dels 4 octets
  (si no hi és, es dona error); el nom PN és el nom en minúscules (`rb1`). La resta (tipus,
  interfície i subxarxa) surt del kit. Els mòduls GSD són els del dispositiu de la biblioteca GSD del
  catàleg, que és el que es copia en generar: per al S536, `DIO1`, `DIO2` i `REC` (`DIO 1024`). Entre
  `DIRECCIÓN:` i el primer octet hi pot haver cel·les buides.
  - **Adreces**: si el full té una cel·la `PROFINET` seguida d'un número (p. ex. `2738`), els mòduls
    van seguits des d'aquest byte, amb la mateixa adreça d'entrada i sortida (`DIO1` 2738, `DIO2` 2866,
    `REC` 2994). Si no n'hi ha, es posen després dels eixos.
  - **Senyals**: a la fila de capçalera amb `INPUT` i `OUTPUT`, el costat `INPUT` (entrades del robot =
    `%Q` del PLC) i el costat `OUTPUT` (sortides del robot = `%I`) tenen les columnes `GROUP`, `INT`,
    `BYTE`, `Bit` i `DESCRIPCIÓ`. Es crea un tag per cada senyal que té descripció: els bits són
    `Bool` (`Q_RB1_UI6`, `Q_RB1_DI17`, `I_RB1_UO2`, `I_RB1_DO33`), i els grups (fila amb
    `GROUP` i `INT`) són `Int` al byte `INT` (`Q_RB1_GI4` `%QW…`, `I_RB1_GO20` `%IW…`). El `BYTE` només
    cal al bit 0; els bits següents fan servir l'últim. El comentari és la descripció, i la taula és
    el nom del robot. Una adreça fora dels mòduls, o un nom o una adreça repetits, és un error.
- **Adreces**: l'inici de cada targeta és el del full; la longitud és la mida real del mòdul (si el
  full en diu una altra, surt com a informació). Els eixos SEW no tenen adreça al full: les dades de
  procés van des del byte 800 (`--axis-start`) i els mòduls PROFIsafe des del 500
  (`--safety-start`), en l'ordre de SEW COM, amb la mateixa adreça d'entrada i sortida, saltant els
  rangs ocupats. Amb `tia` les col·loca TIA.
- **Comprovacions** (error = no s'escriu res): E/S contra adreça, etiqueta contra adreça, adreça
  dins dels bytes de la targeta, símbols / adreces / IP repetits, IP dins de la subxarxa de la CPU,
  targetes consecutives, primera targeta ET200SP amb BaseUnit clara, ordre del cable a SEW COM,
  noms de dispositiu repetits (p. ex. dues pestanyes de robot amb el mateix nom),
  referències que no són al catàleg, adreces que se solapen. Cada error indica `full!cel·la`.
- **Tipus nous**: els mòduls GSD dels eixos que no són al catàleg es creen i es llisten com a
  `NEW TYPE`; s'han d'afegir al catàleg font i publicar (`--catalog-source-init <Catalog.db> <csv>`
  amb el `Catalog.csv` generat, o *Catalog › Import types from CSV…* a TIAO).
- **Sortida**: sense errors, escriu els CSV (a `--csv` o a `<db>\<nom>_engineering_csv`) i la base
  de dades. `--dry-run` només informa.
- **Ports IO-Link (ET200eco `6ES7148-6JD00-0AB0`)**: una fila d'entrada amb rang (`I100..102`) i
  `IO-Link <n>` a la columna M és el port `Port_<n>` del mòdul `4 IO-L`. L'inici surt del full, i la
  longitud és la de TIA (3 bytes): si el full en diu una altra, surt com a informació. Si la fila té
  símbol, es crea un tag `Word` al primer byte (`I_B1_M5_DC` `%IW100`), amb la descripció com a
  comentari. Un símbol buit o amb `*` deixa l'adreça sense tag (avís). Només ports d'entrada.
- **Grups de potencial (ET200SP)**: la BaseUnit de cada targeta (`6ES7193-…` després de la
  referència del mòdul) es guarda al mòdul (columna `BaseUnit` de `Modules.csv`, `modules.base_unit` a
  la base de dades, esquema v5). En generar s'escriu a TIA, i TIA en dedueix el grup de potencial: una
  BaseUnit clara (`…-0DA0`) obre un grup nou i una de fosca (`…-0BA0`) continua el de l'esquerra. La
  primera targeta ha de tenir una BaseUnit clara (error si no). `--extract-hardware` també llegeix la
  BaseUnit de cada mòdul de TIA.
- **A TIAO**: *Hardware › Import an electrical-engineering workbook* (*Import workbook* /
  *Check only* = `--dry-run`). Escriu a `<P>\Hardware\<P>.db` i els CSV a `<P>\Csv\`.

---

## 23f. Plantilles de tags per tipus de mòdul: `--catalog-set-tag-templates`, `--catalog-tag-templates`, `--catalog-delete-tag-templates`

```
TiaOpennessApp --catalog-set-tag-templates <source.db> <plantilles.csv> [--types=<carpeta XML>]
TiaOpennessApp --catalog-tag-templates <source.db|catalog.db> [--csv=<sortida.csv>]
TiaOpennessApp --catalog-delete-tag-templates <source.db> <typeKey>
```

Funcions d'administrador del catàleg (esquema v4). Una plantilla diu quins I/O tags rep **cada mòdul**
d'un tipus del catàleg; s'apliquen en importar el full d'enginyeria (23e). Fitxer de plantilles, una
línia per tag (`;`, `#` = comentari, la capçalera és opcional):

```
TypeKey;Name;IoType;Offset;DataType;TagTable;Comment
UHX65-RV60_08PD;{NAME}_IN;I;0;"PD MDX90A_IN";{DEVICE}_F-I/O module;
UHX65-RV60_FS;{NAME}_IN;I;0;"F-I/O module_IN";{DEVICE}_F-I/O module;
```

- `{NAME}` = nom del mòdul (`UM1_DC`, `F-UM1_DC`), `{DEVICE}` = dispositiu (`122PN`). `TagTable` buida =
  nom del dispositiu. `Offset` = byte des de l'inici I/Q del mòdul, o `byte.bit` per a un Bool.
- **Dispositius GSD amb la I/O en submòduls** (p. ex. `DIO1`, `DIO2`, `REC` sense fila de mòdul):
  la plantilla va al tipus del dispositiu. El mòdul capçal (`{NAME}` = nom del dispositiu) no té
  adreça pròpia, i l'offset compta des del primer rang I/Q del dispositiu. Els robots dels kits no
  ho fan servir: els seus tags surten del full (23e).
- `DataType`: tipus elemental (`Bool`, `Word`...) o un **tipus PLC** entre cometes. Els tipus PLC
  surten de `--types` (carpeta d'XML exportats de TIA; la subcarpeta és la carpeta del tipus a TIA).
  Es pot donar la carpeta `<P>\Program\types` d'un `--extract-program`: el primer nivell (el nom del
  PLC) no forma part de la carpeta del tipus. Només es guarden al catàleg els que fan servir les
  plantilles (i els que aquests fan servir); un tipus que falta és un error.
- Les plantilles d'un tipus es reemplacen senceres; els tipus PLC s'afegeixen o reemplacen per nom.
- Cal **publicar** el catàleg perquè els projectes les tinguin.
- **A TIAO** (administrador): *Catalog › Tag templates*. Llista de tipus amb plantilles, graella
  editable per tipus (*Add type*, *Save templates*, *Delete templates*), *Import CSV…* / *Export CSV…*
  amb el mateix format, i els tipus PLC del catàleg amb qui els fa servir: *Import from folder…* (XML
  exportats, també la carpeta `types` d'un `--extract-program`) i *Delete unused*.
- A la base de dades del projecte els tipus van a la taula `plc_types` (esquema v4) i als CSV a la
  carpeta `PlcTypes\`. En generar a TIA (`--generate-hardware`), els tipus que falten al PLC
  s'importen (a la seva carpeta) abans de crear els tags; els que ja hi són no es toquen.

---

## 23d. Programa en .db: `--extract-program`, `--generate-program`, `--program-info`, `--program-to-csv`, `--csv-to-program`

Cada projecte té la seva carpeta de programa:

```
<P>\Program\
  ProgramBlocks.db           una fila per bloc / UDT / taula de variables (ordre d'importació)
  blocks\<PLC>\<grup>\...\<Bloc>.xml
  types\<PLC>\...\<UDT>.xml
  tags\<PLC>\...\<Taula>.xml
```

Els XML són SimaticML tal com els exporta TIA (mateixes regles que `--export-blocks`).
`ProgramBlocks.db` guarda, per a cada element: PLC, grup (`group_path`), tipus
(`kind`: `Block`, `Type`, `TagTable`), nom, namespace, número, autonumeració, tipus de
bloc, llenguatge, layout de memòria, títol, comentari, fitxer XML i el seu **SHA-256**.
La vista `program_tree` en dona l'estructura de carpetes.

```
TiaOpennessApp --extract-program <projecte.ap21> [--name=<P>] [--device=<PLC>]
TiaOpennessApp --generate-program <P|ProgramBlocks.db> <plantilla.ap21> <directoriDestí> [nomProjecte] [--override] [--no-compile] [--force]
TiaOpennessApp --program-info <P|ProgramBlocks.db>
TiaOpennessApp --program-to-csv <P|ProgramBlocks.db> [directoriSortida]
TiaOpennessApp --csv-to-program <directoriCsv> <P|carpetaPrograma>
```

- **`--extract-program`**: exporta el programa a una carpeta nova i només
  substitueix `<P>\Program\` quan ha acabat; l'anterior queda a `<P>\Program.bak`.
- **`--generate-program`**: igual que `--generate-blocks` (clona la plantilla i hi
  importa per passades, compila i desa), però llegeix `ProgramBlocks.db`. La plantilla
  ha de tenir el maquinari: per exemple, el projecte creat per `--generate-hardware`.
  Abans de connectar a TIA comprova els SHA-256: si falta algun XML s'atura, i si
  n'hi ha de modificats també, llevat de `--force`. Nom per defecte: `<P>_program`.
- **`--program-info`**: PLCs, carpetes, comptadors per tipus i estat dels XML
  (sortida 1 si en falten o n'hi ha de modificats).
- **`--program-to-csv`** / **`--csv-to-program`**: `Blocks.csv` + `blocks\`, `types\`,
  `tags\`. La carpeta CSV és la mateixa que fan servir `--export-blocks` i
  `--generate-blocks`.

### Dependències de blocs (catàleg de blocs, ROADMAP B1)

```
TiaOpennessApp --block-deps <P|ProgramBlocks.db> <bloc>[,<bloc>...] [--device=<PLC>] [--with-db=<DB>[,<DB>...]] [--with-tags=<taula>[,<taula>...]] [--tree]
```

Llegeix els XML de `<P>\Program\` (no cal TIA) i mostra el **paquet** que formarien els
blocs arrel: els FB, FC i UDT que necessiten (crides, tipus de les variables,
multiinstàncies), més els requisits que no hi entren:

- **DB globals** que fan servir: requisit, o membres del paquet amb `--with-db`.
- **DB d'instància**: no entren al paquet (s'hi afegeix el FB); la generació del
  programa els crea.
- **Tags i constants** de les taules de variables, amb la taula de cada un: requisit,
  o la **taula sencera** com a membre del paquet amb `--with-tags` (per taula; els UDT
  dels seus tags també hi entren). Els noms amb espais van entre cometes:
  `"--with-tags=Marcas Standar S7-1515"`.
- **Constants de sistema** (identificadors de hardware, p. ex. `MC120~UM1_PD`) i
  **DB d'instància d'instruccions de sistema** (ESTOP1, ACK_GL…), que crea TIA.

`--tree` mostra l'arbre de crides. `WARN` = un nom que no és al programa.
`--device` cal si el programa té més d'un PLC.

### Paquets de blocs al catàleg (ROADMAP B2)

```
TiaOpennessApp --block-package-add <catalogSource.db> <P|ProgramBlocks.db> <bloc>[,<bloc>...] --id=<id> [--name="..."] [--version=<v>] [--description="..."] [--device=<PLC>] [--with-db=<DB>[,<DB>...]] [--with-tags=<taula>[,<taula>...]]
TiaOpennessApp --block-package-list <catalogSource.db|carpetaCatàlegAprovat> [--public-key=<fitxer>] [--details]
TiaOpennessApp --block-package-delete <catalogSource.db> <id>
```

- **`--block-package-add`**: calcula el paquet com `--block-deps` i el desa al catàleg
  font: la definició a la taula `block_packages` (esquema v3 del catàleg) i els XML a
  `<font>.files\block-packages\<id>\`. Si l'id ja existeix, en fa una **versió nova**
  (per defecte la versió següent, p. ex. 1.0 → 1.1) i manté el nom i la descripció si no
  es tornen a donar. S'atura si algun XML del programa falta o s'ha modificat.
- Una taula de variables inclosa (`--with-tags`) hi va sencera, amb les seves adreces:
  en afegir el paquet a un projecte (`--add-block-package`), un `WARN` avisa dels tags
  que ja són a una altra taula del programa (TIA els refusaria).
- En publicar (`--catalog-publish` o la pestanya Publish), els XML dels paquets entren
  al paquet signat: un XML modificat fa que el catàleg deixi de ser vàlid. També es
  comprova que cada paquet tingui exactament els seus XML amb el SHA-256 desat.
- **`--block-package-list`**: amb un `.db` llista el catàleg font i comprova els XML
  (sortida 1 si n'hi ha de modificats o que falten); amb una carpeta, verifica la
  signatura del catàleg aprovat i en llista els paquets.

A TIAO: **Catalog › Blocks** (New package…, New version…, Delete, nom i descripció).

### Afegir un paquet aprovat al programa d'un projecte (ROADMAP B3)

```
TiaOpennessApp --add-block-package <P|ProgramBlocks.db> <idPaquet> [--catalog=<carpetaCatàlegAprovat>] [--device=<PLC>] [--group=<carpeta>] [--replace] [--dry-run] [--public-key=<fitxer>]
```

- Agafa el paquet del **catàleg aprovat** (per defecte el de `--set-approved-catalog`;
  se'n verifica la signatura) i en copia els XML a `<P>\Program`. A `ProgramBlocks.db`
  (esquema v2) cada bloc guarda l'origen: `package_id`, `package_version` i el SHA-256
  de l'XML aprovat. Després, `--generate-program` l'importa com qualsevol altre bloc.
- `--device`: PLC del programa (obligatori si el programa té més d'un PLC o encara no
  existeix; llavors se'n crea un de nou). `--group`: carpeta on van els blocs nous (les
  carpetes del paquet hi queden a sota).
- Els blocs es comparen pel **contingut** de l'XML, no pels bytes: s'ignoren
  `DocumentInfo` (hora d'exportació) i el número de bloc.
  - mateix contingut → `Unchanged` (o `Adopt` si el bloc no tenia origen: només es desa l'origen);
  - mateix codi, només canvien títols/comentaris (p. ex. el projecte no té les traduccions) → `Update`;
  - d'una versió anterior del mateix paquet → `Update`;
  - codi diferent i d'un altre origen → `Conflict` (error; amb `--replace` se substitueix, amb avís).
- **Números**: es manté el número original si està lliure al PLC; si no, el bloc pren el
  següent lliure (s'escriu a l'XML copiat) i surt un avís.
- `NEEDS`: el que el paquet fa servir i el programa no té (DB globals no inclosos, DB
  d'instància a crear, variables PLC, constants, identificadors de hardware). Són avisos.
- Els blocs que eren d'una versió anterior del paquet i ja no hi són es queden al programa (avís).
- El programa anterior es guarda a `Program.bak`. `--dry-run` només mostra el pla.
- En tornar a extreure el programa (`--extract-program`, `--csv-to-program`), cada bloc
  conserva l'origen si el contingut de l'XML no ha canviat.
- `--program-info` mostra quants elements de cada paquet té el programa.

A TIAO: pàgina **Program › Add block package…** (llista de paquets aprovats, PLC, carpeta,
"Replace…" i vista prèvia dels canvis abans d'afegir-lo).

---

## Carpetes de les ordres legades (appsettings.json)

Les carpetes `imports\`, `exports\` i `catalog\` ja no tenen valors per defecte: no es creen
i cap ordre no les busca sola. Les ordres legades les prenen dels arguments o, si no n'hi ha,
de les claus explícites d'appsettings.json: `Import:DocsPath`, `Import:CatalogPath`,
`Export:DocsPath` i `Export:CatalogPath`. Si cap dels dos hi és, l'ordre s'atura amb `ERROR` i
codi de sortida 1. Les ordres de TIAO (`--paths`, `--generate-hardware`, …) fan servir només
les carpetes de dades de TIAO (`TIAO\<Projecte>\`, `TIAO\Catalog\`).

Les comandes que accepten `[catalogCsv]` opcional el resolen així:

1. Argument de l'ordre.
2. Si no: la clau `Import:CatalogPath` (si el fitxer o la seva carpeta existeixen).
3. Si no: error.

`--csv-to-xlsx`, `--generate-template` i les comandes de generació esperen dins
de `<docsDir>` els fitxers amb noms fixos:

- `Devices.csv`
- `Modules.csv`
- `Subnets.csv`
- `Interfaces.csv`
- `IoTags.csv` (opcional)
- `ModuleAddresses.csv` (opcional)
- `Blocks.csv` (opcional; només el fan servir `--generate-blocks` i la validació)

El directori de documents, si no es dona com a argument, és el valor de `Import:DocsPath` d'appsettings.json.

## Exemples

```powershell
# Validar documents sense tocar TIA
TiaOpennessApp.exe --validate-docs "imports"

# Generar projecte complet (sense comparació)
TiaOpennessApp.exe --generate-project "imports" "bin\catalog\Catalog.csv"

# Generar els CSV de documents des del projecte real
TiaOpennessApp.exe --export-docs "C:\Users\DPTO_ELECT\Documents\Automation\AE82\AE82.ap21"

# Comparar dues topologies (JSON generats externament)
TiaOpennessApp.exe --diff-topology "topologia\esperada.json" "topologia\actual.json"

# Generar la plantilla XLSX
TiaOpennessApp.exe --generate-template "imports\template.xlsx"

# Convertir CSV a XLSX
TiaOpennessApp.exe --csv-to-xlsx "imports" "imports\project.xlsx"

# Convertir XLSX a CSV
TiaOpennessApp.exe --xlsx-to-csv "imports\project.xlsx" "imports\generated"

# Generar la base de dades SQLite a partir dels CSV
TiaOpennessApp.exe --import-db

# Regenerar els CSV a partir de la base de dades SQLite
TiaOpennessApp.exe --db-to-csv
```

> **Nota**: les comandes que obren o generen projectes (`--generate-project`,
> `--dump-type-id`, `--plug-diagnose`,
> `--export-docs`, `--dump-subnets`, `--dump-interfaces`) requereixen TIA Portal
> V21 amb Openness instal·lat, l'usuari al grup `Siemens TIA Openness` i
> l'executable a l'AllowList (executar `fix_allowlist.bat` com a administrador
> després de recompilar).

## Manifest del projecte: `--project-manifest`

Cada projecte TIAO (`TIAO\<P>\`) té un `project.json` que relaciona la base de dades de
hardware amb la del programa. Es regenera sol després de les ordres que escriuen aquestes
bases de dades (`--extract-hardware`, `--csv-to-hardware`, `--import-engineering`,
`--extract-program`, `--csv-to-program`, `--add-block-package`), només si el contingut
canvia. Conté: fitxers, nombre de dispositius i blocs, versió de catàleg i els PLC que
fa servir el programa.

```
TiaOpennessApp --project-manifest [P]
```

Sense `P` regenera tots els projectes i diu quants n'ha escrit. Amb `P` mostra el manifest
del projecte i comprova que els PLC del programa existeixin al hardware del mateix projecte
(`program link: OK` o `NOT OK`).

`--generate-program` refusa generar si algun PLC del programa no és al hardware del projecte
(error abans de connectar amb TIA). Amb `--force` ho fa igualment, com a avís.
