# STAB-02B.2 — Diagnóstico de inicio del launcher

**Resultado:** PARCIAL.  
**Rama:** `feature/STAB-01-windows-startup`.  
**Base revisada:** `5d3008f`.  
**Fecha:** 2026-11-19/20 UTC.  
**main/develop:** sin cambios.  
**Remotos:** ninguno.

## Preservación

Al iniciar había tres cambios sin commit: `LauncherRuntime.cs`, `Program.cs` y `RuntimeHostTests.cs`. Se conservaron y ampliaron; no se ejecutaron `git reset`, `git clean` ni comandos para descartar cambios.

## Causa inmediata demostrada

El primer EXE publicado con diagnóstico produjo esta secuencia en una SQLite temporal:

1. `hostStarted=true`, `hostReady=true`, dirección configurada `http://127.0.0.1:5191` y `sqliteLockHeld=true`.
2. El launcher falló en `health-check` con excepción raíz `System.Net.Sockets.SocketException`, antes de completar el proceso.
3. Durante el cierre quedó `hostStarted=false`, sin listener reportado y `sqliteLockHeld=false`.

Evidencia redactada: `.artifacts/stab-02b2-smoke-9d706ef9df1a4b428bb7ce5e34202914/launcher-startup.jsonl`. El archivo contiene solo marcas temporales, fase, componente, tipos/HRESULT y estados; no guarda mensajes de excepción, rutas, datos SQLite, cuerpos HTTP ni credenciales.

La causa inmediata era el auto-chequeo HTTP del launcher hacia su propio `127.0.0.1:5191/health`: fallaba con `SocketException` incluso después de que ASP.NET Core declarara readiness y listener. Por ese error se ejecutaba el cierre y el puerto dejaba de estar disponible. La causa del rechazo de loopback dentro de este entorno parece estar relacionada con aislamiento entre procesos; no se pudo certificar la conectividad entre procesos aquí.

## Corrección aplicada

- El launcher ya no depende de una solicitud HTTP de sí mismo para iniciar.
- Después de `WebApplication.StartAsync`, comprueba `HostReadiness.IsReady` y que Kestrel haya enlazado exactamente `http://127.0.0.1:5191`.
- SQLite sigue bloqueada exclusivamente por `DatabaseMigrationHostedService`; no se agregó otro mecanismo de lock.
- La parada intenta cerrar named pipe, host y servicios incluso si una etapa de apagado falla; `DisposeAsync` conserva la liberación final del lock.
- Se agrega un log local en `%LOCALAPPDATA%\DeveloperControlCenter\logs\launcher-startup.jsonl`. `DCC_LAUNCHER_DIAGNOSTICS_PATH` permite dirigirlo a una ruta temporal para certificaciones. El logger omite mensajes y datos de excepción.
- `DCC_LAUNCHER_SMOKE_TEST=1` es un modo temporal de certificación: no abre el navegador y termina el loop WinForms automáticamente después de 30 segundos. No sustituye una observación visual.

## Reproducción con publicación nueva

Se creó una publicación autocontenida nueva, sin reutilizar las carpetas de las publicaciones anteriores:

`C:\Users\jdojeda\AppData\Local\Temp\dcc-launcher-publish-stab02b2-smoke-30s-ccf1f694afeb4f39acb56ea3fae245f1`

Antes del inicio se comprobó que el puerto 5191 estaba libre. Se configuró explícitamente:

- `ASPNETCORE_ENVIRONMENT=Production`.
- `Database__Profile=Personal`.
- `Database__PersonalPath=C:\Desarrollo\DeveloperControlCenter\.artifacts\stab-02b2-exe-final-0b3a6bb6cb434399bfcb6017d4ea7501\personal.db`.
- Log diagnóstico en la misma carpeta temporal.
- Sin tokens ni conexiones configuradas en la base vacía.

El EXE real terminó en código 0. Su log muestra `ready`, `smoke-host-ready`, `smoke-complete` y `shutdown-complete`; durante ready informó host iniciado/listo, listener configurado en loopback y lock SQLite retenido. Al finalizar informó host detenido, sin direcciones reportadas y lock liberado. La base temporal se inicializó; no se abrió ni cambió la base Personal predeterminada.

## HTTP y listener

Durante la ventana de smoke, solicitudes `curl` desde otro proceso a `/health`, `/`, una ruta SPA y los assets publicados fallaron con `curl (7)`, “Could not connect to server”. Las consultas `netstat` desde el proceso de pruebas tampoco mostraron `:5191`. No se observó HTTP 200 del EXE ni se certificó la respuesta a una IP LAN. Esos intentos no cuentan como éxito.

La prueba automatizada `ProductionLauncherHostTests` sí inicia el host Production en modo launcher y consulta `/health` con HTTP en el mismo proceso de pruebas; pasó. Esta prueba valida el host, no elimina la limitación de conectividad entre procesos del smoke del EXE.

## Validaciones

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: pasó, 0 advertencias/errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build -m:1`: 142/142 aprobadas (41 unitarias, 98 integración, 3 launcher).
- `npm run build`: pasó.
- `npm run lint`: pasó.
- EF Core `has-pending-model-changes`: sin cambios. La herramienta 10.0.9 avisó que el runtime es 10.0.13.
- Publicación autocontenida `win-x64`: pasó.
- React Doctor: pendiente. npm devolvió `ENOTFOUND registry.npmjs.org`; no se cambiaron dependencias para ocultarlo.
- `git diff --check`: se ejecutó al cierre; los avisos LF/CRLF no representan errores de whitespace.

## Límites y siguiente paso

La causa inmediata del cierre original quedó corregida y el EXE real ahora completa la inicialización y el apagado con su lock liberado. STAB-02B.2 no cumple COMPLETO porque el EXE publicado no obtuvo una respuesta HTTP observable desde otro proceso en este entorno. La navegación React real, la instancia secundaria, la IP LAN y la apertura del navegador predeterminado siguen sin certificación. No se repitió Computer Use ni se observó visualmente la bandeja, respetando la interrupción previa.

Clasificación: **PARCIAL**. Repetir el smoke HTTP en un Windows interactivo sin aislamiento entre procesos; exigir `/health` 200, `GET /` y assets 200, luego comprobar que el puerto y lock se liberan al salir. No avanzar a STAB-02C.
