# STAB-02C — Certificación portable Windows x64

**Estado:** COMPLETO. El build limpio, el ZIP 0.1.1, la certificación manual HTTP/persistencia y la validación SQLite de solo lectura están documentados.
**Fecha:** 20/11/2026.  
**Rama:** `feature/STAB-01-windows-startup`.  
**Commit base de empaquetado:** `f5aa77e`.  
**Versión:** `0.1.0` (`win-x64`, self-contained).  
**main/develop:** sin cambios.  
**Remotos:** ninguno.

## ZIP

- Ruta: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.0.zip`.
- Tamaño: 65,940,448 bytes.
- SHA-256: `AB30FD7270CE5614375AC9768F877C733FE83B3FAF6C4AD43F2ADF8A14A0A431`.
- 435 entradas. Se extrajo fuera del repositorio sin error.
- Incluye `DeveloperControlCenter/DeveloperControlCenter.Launcher.exe`, runtime autocontenido, configuración Production, `wwwroot/index.html`, JS/CSS versionados, README y `build-info.json`.
- Inspección ZIP: no hay `.db`, sidecars SQLite, `.log`, PDB, `.env`, secretos JSON, PEM/PFX/P12 ni archivos de clave.

## Procedimiento de publicación

Se implementó `scripts/Publish-PortableWindows.ps1`. Por defecto ejecuta `npm ci`, `npm run build`, restore con RID `win-x64`, publish Release self-contained, verifica configuración/runtime/assets, genera el README del paquete, revisa los archivos prohibidos, valida las entradas del ZIP y muestra SHA-256. Rechaza sobrescribir un ZIP de la misma versión.

Para esta ejecución se usó `-SkipNpmCi` porque el equipo había reportado DNS sin acceso al registry npm. El build de React se realizó con las dependencias ya instaladas del workspace; `npm run build` pasó. El camino predeterminado con `npm ci` está implementado pero no se certificó en esta ejecución sin red.

El publish restauró y compiló el runtime incluido .NET/ASP.NET Core/Windows Desktop 10.0.13 para `win-x64`. No se instaló ni cambió ninguna herramienta global. La prueba de ejecución limitó el `PATH` del launcher a `C:\Windows\System32;C:\Windows`; `where.exe` no encontró `dotnet`, `node` ni `npm`.

## Ejecución fuera del repositorio

- ZIP extraído en `%TEMP%\DCC-STAB02C-a3a781f3871b488e9bb6e2f0bfa2e46a\extracted`, no dentro del checkout.
- SQLite: `%TEMP%\DCC-STAB02C-a3a781f3871b488e9bb6e2f0bfa2e46a\data\personal.db`, configurada explícitamente por `Database:PersonalPath`. No se consultó la base Personal real.
- Launcher extraído PID `56380`; listener `127.0.0.1:5191`, propiedad del mismo PID.
- `GET /health`, `GET /`, `GET /api/projects/` y `GET /assets/index-DfeRf0Xi.js`: HTTP 200.
- SQLite fue creada en la ruta temporal: 14 migraciones, `integrity_check=ok`, cero errores FK, cero proyectos iniciales.
- El log `ready` registra `hostStarted=true`, `hostReady=true` y `sqliteLockHeld=true`.

## Validaciones automatizadas

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: pasó, cero advertencias/errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build`: 142 aprobadas, cero fallos/omitidas (41 unitarias, 98 integración, 3 launcher).
- `npm run build`: pasó.
- `npm run lint`: pasó.
- EF Core model check: sin cambios pendientes; EF Tools 10.0.9 advierte que runtime es 10.0.13.
- ZIP reabierto y extraído correctamente; SHA-256 calculado.
- `git diff --check`: se ejecutó después de la documentación; pasó.

## Interacción de bandeja y cierre

El usuario confirmó que seleccionó **Salir** en la bandeja de la instancia portable. El registro local contiene `shutdown-complete` a las `2026-11-20T19:13:11Z`, con `hostStarted=false`, `listenerAddresses=[]` y `sqliteLockHeld=false`. La comprobación posterior confirmó que PID `56380` ya no existe y que no hay listener en `127.0.0.1:5191`.

Se abrió y liberó con exclusión `FileShare.None` el lock correspondiente a la ruta canónica de la base temporal. La base siguió presente y validada en modo de solo lectura: `integrity_check=ok`, cero filas en `foreign_key_check`, 14 migraciones y cero proyectos. No se forzó el cierre ni se borraron la base, WAL, SHM o archivo de lock.

La acción de salida en bandeja fue confirmada manualmente por el usuario; la automatización no tuvo acceso a esa ventana. La prueba de React fue HTTP (`/` y el asset JS respondieron 200), no una revisión visual de la interfaz.

## Riesgos y límites

- No se probó en una segunda VM Windows limpia; self-contained y `PATH` restringido verifican la ausencia de dependencia observable de SDK/Node en el proceso, no sustituyen una matriz de equipos.
- No se modificaron datos personales, `main`, `develop` ni remotos. No se añadió MSI/MSIX ni actualización automática.

## STAB-02C.2 — Revalidación del ZIP 0.1.1

**Resultado:** PARCIAL, detenida antes de ejecutar DCC por el control previo de conectividad.

- Inicio de la verificación: árbol limpio, rama `feature/STAB-01-windows-startup`, HEAD `2c7373ff38935baa0dcafab51398e743c5abe183`; `main` y `develop` conservaban sus commits registrados en este informe.
- El SHA-256 del ZIP 0.1.1 coincidió con el esperado: `A04D0059AEE857F0917F67142DBFC02D80BDCE1CF5D9732C1D5C90BF5C3DEDAC`. `zipfile.testzip()` devolvió `None`; contiene 435 entradas.
- El ZIP 0.1.0 conservó SHA-256 `AB30FD7270CE5614375AC9768F877C733FE83B3FAF6C4AD43F2ADF8A14A0A431`.
- El puerto 5191 estaba libre. Se inició un servidor HTTP mínimo en `127.0.0.1:5192`; `netstat` observó LISTENING (PID 52028), pero `curl.exe --noproxy "*" -sS -D - --max-time 5 http://127.0.0.1:5192/ -o NUL` falló con código 28 (`Failed to connect`, expiró aproximadamente a 1.01 s).
- Según el criterio de parada, no se extrajo ni ejecutó DCC 0.1.1. No se modificó firewall, proxy, configuración global, código ni ZIP. El servidor de control temporal se detuvo y ambos puertos 5191 y 5192 quedaron libres.
- Quedan sin ejecutar en esta ronda: extracción nueva, HTTP de `/health`, React/API, bandeja, cierre coordinado y persistencia tras reinicio. La evidencia de ejecución anterior del ZIP 0.1.1 sigue documentada en la sección STAB-02C.1 y permanece parcial.

La causa no se atribuye al launcher: el entorno volvió a impedir una petición HTTP local entre procesos incluso contra el servidor de control. STAB-02C permanece **PARCIAL** hasta repetir esta certificación en una sesión Windows donde el servidor de control responda correctamente.

## STAB-02C.2 — Integridad SQLite y cierre de certificación

El usuario confirmó manualmente en una sesión Windows normal de PowerShell que el ZIP 0.1.1 exacto respondió HTTP 200 en `/health`, `/` y `/api/projects/`; React cargó, y el proyecto sintético se conservó después de cerrar y reabrir DCC con el mismo ID `beeee35a-a218-4344-b47e-9de0f3533e48`. Reportó un solo proyecto, segundo cierre correcto, proceso terminado, puerto 5191 libre, lock disponible y WAL/SHM ausentes al cerrar.

Esta sesión verificó antes de abrir SQLite que no había proceso `DeveloperControlCenter.Launcher` y que no existía listener en 5191. La base comprobada fue exclusivamente `C:\Users\jdojeda\AppData\Local\Temp\DCC-Manual-f8f201f2fba74e789a3d128d8c29a4be\dcc-test.db`; se rechazó explícitamente usar la ruta Personal de LocalAppData.

Se utilizó `Microsoft.Data.Sqlite` de las dependencias Release existentes del proyecto, `Mode=ReadOnly` y `PRAGMA query_only=ON`. Antes de consultar los datos se confirmó en `sqlite_master` que el nombre real de la tabla es `Projects`; `PRAGMA table_info('Projects')` mostró `Id, Name, Description, CreatedAtUtc, UpdatedAtUtc`.

| Consulta | Resultado |
|---|---|
| `PRAGMA integrity_check` | `ok` |
| `PRAGMA foreign_key_check` | 0 filas |
| `SELECT COUNT(*) FROM __EFMigrationsHistory` | 14 |
| `SELECT COUNT(*) FROM Projects` | 1 |
| `SELECT COUNT(*) FROM Projects WHERE lower(CAST(Id AS TEXT)) = lower($id)` | 1 para el ID esperado |

El ID se almacenó en SQLite en mayúsculas (`BEEEE35A-A218-4344-B47E-9DE0F3533E48`), equivalente al GUID informado. El único registro tiene nombre `STAB-02C2-PRUEBA-PERSISTENCIA`; no hay duplicados.

Después de cerrar la conexión de lectura, el archivo principal seguía presente y SQLite mostraba `dcc-test.db-wal` de 0 bytes y `dcc-test.db-shm` de 32,768 bytes. No se borraron ni alteraron manualmente. La base se abrió en modo lectura y las consultas fueron exclusivamente de lectura; no se ejecutaron migraciones, reparaciones ni sentencias de escritura. La ausencia de sidecars fue reportada por el usuario tras el cierre de DCC; su presencia posterior a la inspección SQLite queda registrada como estado observado tras esa lectura, sin atribuir su origen con certeza.

Con la evidencia manual del usuario para HTTP, React, reapertura y segundo cierre, más la validación SQLite independiente, STAB-02C queda **COMPLETO**. No se hizo merge; `main` y `develop` permanecen intactas.

## STAB-02C.1 — Build limpio y reproducibilidad

### npm y restauración limpia

- Node.js `v24.22.1`; npm `11.7.0`.
- Registry efectivo: `https://registry.npmjs.org/`; proxy y HTTPS proxy: `null`. No se modificó configuración global ni se desactivaron verificaciones TLS.
- `npm cache verify` reportó cero entradas antes de restaurar. `Resolve-DnsName registry.npmjs.org` devolvió **Acceso denegado** en el proceso aislado y `curl --noproxy "*" -I https://registry.npmjs.org/` falló con código 6 (`Could not resolve host`).
- Se creó una copia desde `git archive HEAD` en `C:\Users\jdojeda\AppData\Local\Temp\DCC-STAB02C1-clean-e5ad31e`; antes de restaurar no tenía `node_modules`, `.artifacts` ni artefactos de build.
- Con acceso de red autorizado, `npm ci --no-audit --fund=false` terminó con código 0 y agregó 28 paquetes. `npm run build` y `npm run lint` terminaron con código 0 desde esa copia.
- SHA-256 de `package-lock.json` antes y después: `6A75B656B0E5AD609E5B1919EC5B7315B130386F07F08E762A4358A7DAD840BB`; no cambió.
- El script inicialmente falló en una copia sin `.git`, porque asumía que siempre podía resolver `git rev-parse`. Se corrigió para aceptar `-SourceCommit` validado en snapshots limpios y dar un error explícito si falta metadata de Git y no se entrega revisión.
- La repetición de `npm ci` embebida en el script falló una vez en el contexto de red aislado con `npm error Exit handler never called!`. Después de restaurar exitosamente y compilar la copia limpia, el empaquetador se ejecutó con `-SkipNpmCi -SourceCommit e5ad31e`. La restauración limpia quedó comprobada de forma independiente; el empaquetador no duplicó la descarga.

### Nuevo ZIP

- Ruta: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.1.zip`.
- Tamaño: 65,940,138 bytes; SHA-256: `A04D0059AEE857F0917F67142DBFC02D80BDCE1CF5D9732C1D5C90BF5C3DEDAC`.
- Restore y publish Release `win-x64`, self-contained, completaron desde la copia limpia; el manifiesto registra `sourceCommit=e5ad31e`.
- El ZIP pasa `ZipFile.Test` (`testzip=None`), contiene 435 entradas, launcher y `wwwroot/index.html`; la inspección encontró cero archivos prohibidos.
- El ZIP 0.1.0 certificado se conservó sin cambios; su SHA-256 sigue siendo `AB30FD7270CE5614375AC9768F877C733FE83B3FAF6C4AD43F2ADF8A14A0A431`.

### Ejecución del ZIP 0.1.1

- Se extrajo a `C:\Users\jdojeda\AppData\Local\Temp\DCC-STAB02C1-smoke-e5ad31e`, con `Database:Profile=Personal` y `Database:PersonalPath=C:\Users\jdojeda\AppData\Local\Temp\DCC-STAB02C1-smoke-e5ad31e\data\personal.db`; no se usó la base Personal real.
- El log de diagnóstico registra `ready`, `hostStarted=true`, `hostReady=true`, listener `http://127.0.0.1:5191` y lock SQLite activo. `netstat` observó `127.0.0.1:5191` en estado LISTENING.
- El launcher mostró “Developer Control Center is running locally, but Windows could not open the browser.” Una solicitud HTTP de `curl` y otra desde el navegador de prueba a `/health` expiraron; por tanto `/health`, `/`, JS y cierre no están certificados para el ZIP 0.1.1.
- Prueba comparativa: se inició un servidor HTTP mínimo en `127.0.0.1:5192`; `netstat` también lo mostró LISTENING, pero `curl` desde el proceso de prueba igualmente expiró. Esto demuestra una restricción de comunicación loopback entre procesos en este entorno de certificación, aunque no determina por sí solo si es la única causa del fallo de apertura del navegador.
- La instancia terminó al concluir la sesión que la mantenía abierta. Después, `netstat` no mostró listener 5191, el lock pudo adquirirse y liberarse, y SQLite mantuvo integridad. El log no contiene `shutdown-complete` y no hubo confirmación del usuario de elegir **Salir** para 0.1.1; por tanto, la liberación fue comprobada, pero el cierre coordinado no está certificado.

### Regresión en el checkout

- `dotnet build DeveloperControlCenter.sln -c Release`: pasó, 0 advertencias y 0 errores.
- `npm run build`: pasó; `npm run lint`: pasó.
- EF Core `has-pending-model-changes --no-build`: sin cambios de modelo pendientes; persiste el aviso conocido de EF Tools 10.0.9 frente al runtime 10.0.13.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build`: 142 aprobadas (41 unitarias, 98 integración, 3 launcher), cero fallos y cero omitidas; ejecutado con 5191 libre.
- Tras terminar el proceso 0.1.1, la base temporal devolvió `integrity_check=ok`, cero errores FK, 14 migraciones y cero proyectos. El lock correspondiente pudo adquirirse y liberarse. No se borró la base temporal.
- `git diff --check`: se ejecutó tras actualizar este informe; pasó.
