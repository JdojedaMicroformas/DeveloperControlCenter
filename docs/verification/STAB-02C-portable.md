# STAB-02C — Certificación portable Windows x64

**Estado:** PARCIAL. La ejecución portable y el cierre se comprobaron; `npm ci` con el registry quedó pendiente.  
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

- `npm ci` no se ejecutó por la limitación de DNS; el ZIP se generó con `-SkipNpmCi` usando node_modules preexistente.
- La ruta de publicación desde dependencias restauradas de cero está implementada, pero no se certificó sin acceso al registry npm. Por ello el resultado global permanece **PARCIAL** pese a que el paquete generado funcionó y cerró correctamente.
- No se probó en una segunda VM Windows limpia; self-contained y `PATH` restringido verifican la ausencia de dependencia observable de SDK/Node en el proceso, no sustituyen una matriz de equipos.
- No se modificaron datos personales, `main`, `develop` ni remotos. No se añadió MSI/MSIX ni actualización automática.
