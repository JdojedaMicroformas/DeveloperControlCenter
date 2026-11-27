# REL-02A.14B.4 — Candidato portable 0.1.4

**Dictamen:** COMPLETO

**Resultado:** APTO PARA CERTIFICACIÓN PORTABLE 0.1.4

**Rama auditada:** `feature/REL-02-integrations-certification`

**Commit fuente del candidato:** `1e8f55d41034b2b68602e92d3248530d9b45c481`

**Commit funcional certificado:** `a402defcf32f983528da029aeccdf1fd5a3aaf07`

**Fecha:** 26 de noviembre de 2026

## Artefacto

- ZIP: `C:\Desarrollo\DeveloperControlCenter\.artifacts\distribution\DeveloperControlCenter-win-x64-0.1.4.zip`
- SHA-256: `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`
- Tamaño: 66,073,705 bytes.
- Entradas ZIP: 436.
- RID: `win-x64`, self-contained, Release.
- SDK: 10.0.402; runtimes incluidos: Microsoft.NETCore.App, Microsoft.WindowsDesktop.App y Microsoft.AspNetCore.App 10.0.13.
- AssemblyVersion/FileVersion: `0.1.4.0`; ProductVersion: `0.1.4+1e8f55d41034b2b68602e92d3248530d9b45c481`.
- SHA sidecar y manifest coinciden con el ZIP. Manifest: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.4.manifest.json`.

## Procedencia y reproducibilidad

El publicador se ejecutó desde un snapshot `git archive` sin `.git` ni `node_modules`, con commit fuente exacto `1e8f55d41034b2b68602e92d3248530d9b45c481`. La compilación manual reportó exit code 0. El script comprobó `npm ci`, build React, lint sobre los 16 archivos JS/TS, restore/publish self-contained win-x64 y creación del ZIP. `package-lock.json` quedó intacto.

La versión del frontend y los metadatos de launcher/publicación son 0.1.4. El snapshot se generó después de commits locales de preparación de versión y empaquetado: `7175fdb8421eeb133deb0aedfb4a75347b58aba7`, `f43703e4177b31e1691f686b70bfdb27aefcf1e4`, `079b9497f1dc72f5e5f029825df3a4c46b3300ad` y `1e8f55d41034b2b68602e92d3248530d9b45c481`. Ninguno modifica código funcional, dependencias o migraciones.

## Auditorías manuales

| Auditoría | Resultado | Correspondencia y evidencia |
|---|---|---|
| npm | APROBADO; exit code 0; 0 vulnerabilidades informativas, bajas, moderadas, altas o críticas. | `npm-audit-0.1.4.json`; SHA-256 `CFA1D5F146858A69F154479F28B37B2628D56A27EFF57B69D5E0E681A323B7FF`. El informe cuenta 97 dependencias; las 98 entradas del lock incluyen el nodo raíz. El lock del snapshot tiene SHA-256 `A77749FC429790C4CF321434439C26FBF8E62A44882DFF25D4821618388C17A9`. stderr vacío. |
| NuGet | APROBADO; exit code 0; ocho proyectos, `--vulnerable --include-transitive`, cero paquetes vulnerables reportados. | `nuget-audit-0.1.4.json`; SHA-256 `B13C791B6DCB8A33AC4CC6A71B56B92EF33D05B19EB405824068007D9F207E82`. Incluye `https://api.nuget.org/v3/index.json`; stderr vacío. Las rutas auditadas corresponden al checkout limpio en el mismo commit de fuente del snapshot. |
| React Doctor | BLOQUEADO | Se conserva el estado de origen `blocked` por conectividad al registro npm; no se cambió para ocultar el bloqueo. |

El grafo npm auditado coincide con el snapshot por hash de `package-lock.json`, versión 0.1.4 y conteos. La auditoría NuGet cubrió los ocho proyectos y transitivas de la misma revisión limpia; el snapshot de publicación restauró el RID `win-x64`. Se compararon los objetivos base y `win-x64` de los cinco proyectos de publicación: API 36/36, Application 1/1, Domain 0/0, Infrastructure 42/42 y Launcher 18/18 entradas de paquete; no hay paquetes exclusivos del target RID. Los tres proyectos de pruebas no forman parte del paquete. No se modificaron archivos `.csproj` ni el grafo de dependencias respecto a 0.1.3, aparte del número de versión del frontend.

Los cuatro archivos manuales permanecen en `.artifacts/rel-02a-14b-4/manual/`. Los JSON reportan stderr de 0 bytes. El manifest externo se actualizó a `npmAudit=passed` y `nugetAudit=passed`, añadió fecha, procedencia, hashes, conteos y comparación RID, y conservó `reactDoctor=blocked`. La generación original se preserva en `manifest-pre-manual-audits.json` (SHA-256 del manifest original `BD101E40693E5A957496ADE99D821410E21A5B8D6F1F3AD0FACEF6062E24F405`) y en `auditStatusAtPackageGeneration` como `not-run`. Se mantuvieron intactos `generatedAtUtc`, tamaño, cantidad de entradas y SHA del ZIP.

Las release notes versionadas se complementaron después de generar el ZIP con el resultado de estas auditorías. Ese cambio documental no está dentro del ZIP 0.1.4 ni altera su procedencia o hash; el artefacto permanece exactamente el construido desde el commit fuente indicado arriba.

## Inspección estática del ZIP

El ZIP abrió correctamente y contiene 436 entradas, igual al manifest. No hay rutas de extracción inseguras, archivos requeridos ausentes ni coincidencias con los patrones prohibidos: SQLite/sidecars/backups, logs, PDB, PEM/PFX/P12/key, `.env`, `secrets.json`, TRX, testhost, assemblies de pruebas, checkpoints o harness. No se encontraron archivos fuente ni PDB. Se inspeccionaron 12 archivos de texto/configuración; cero coincidencias con patrones de secretos.

La extracción estática quedó en `.artifacts/rel-02a-14b-4/extract-0.1.4-static/`. Se comprobó sin ejecutar el launcher: Assembly/FileVersion, configuración Production con perfil Personal y sin ruta específica de máquina, ausencia de `appsettings.Development.json`, y presencia de los dos assets React referidos por `index.html`. El runtime incluido es autocontenido.

Integridad de paquetes antes/después:

- 0.1.2: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
- 0.1.3: `756CF6FA33999EB96747004057FF189E2B7967A142D4F28FCF23D8F501B1C5CC`.
- 0.1.4: `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`.

No se ejecutó `DeveloperControlCenter.Launcher.exe`. La certificación funcional del runtime portable y la inspección interactiva quedan pendientes; este resultado es una certificación de construcción y contenido estático del candidato.

## Restricciones y riesgos residuales

- El ZIP 0.1.4 es candidato y requiere certificación portable; no es una liberación definitiva.
- La prueba de cancelación SQLite mostró intermitencia en ejecuciones iniciales; el caso aislado y la suite manual de Windows pasaron, pero la causa no está demostrada.
- El benchmark durable de 276 repositorios quedó por encima de la referencia histórica; no se repitió porque este cambio se limita a promoción SQLite.
- La certificación corporativa real de GitHub permanece pendiente.
- React Doctor permanece bloqueado por conectividad.
- No se probó launcher, no se accedió a SQLite Personal o Credential Manager, y no se hicieron llamadas reales a GitHub/Jira.

## Cierre

**REL-02A.14B.4: COMPLETO. APTO PARA CERTIFICACIÓN PORTABLE 0.1.4.** El dictamen autoriza revisar y certificar el candidato; no declara certificado el runtime ni autoriza una distribución definitiva.
