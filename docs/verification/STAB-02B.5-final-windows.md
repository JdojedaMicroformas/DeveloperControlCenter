# STAB-02B.5 — Certificación final de cierre y persistencia

**Resultado:** PARCIAL; STAB-02B permanece abierto.
**Fecha:** 20/11/2026.
**Rama:** `feature/STAB-01-windows-startup`.
**Commit de entrada:** `f834e38`.
**main/develop:** sin cambios.
**Remotos:** ninguno.

## Fase 1 — Cierre de la instancia inicial

El usuario confirmó manualmente que eligió **Salir** en la bandeja, y que el icono desapareció. Esta observación es manual del usuario; no fue certificada mediante Computer Use.

Después de esa confirmación, las comprobaciones locales dieron:

- PID `12296`: ausente.
- Listener `127.0.0.1:5191`: ausente; `netstat -ano` no mostró entradas para el puerto.
- El registro `launcher-startup.jsonl` terminó con `shutdown-complete`, `hostStarted=false`, `hostReady=false`, `listenerAddresses=[]` y `sqliteLockHeld=false`.
- Se adquirió y liberó correctamente el archivo de exclusión correspondiente a la ruta SQLite existente usando `FileShare.None`; no se borró ni recreó el archivo de lock.

Base temporal conservada y verificada: `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/personal.db`. La ruta Personal predeterminada no se consultó.

## Fase 2 — Validaciones

| Validación | Resultado |
|---|---|
| `dotnet build DeveloperControlCenter.sln -c Release --no-restore` | Aprobado; 0 advertencias, 0 errores. |
| `dotnet test DeveloperControlCenter.sln -c Release --no-build` | Aprobado; 142/142, 0 fallos, 0 omitidas: 41 unitarias, 98 integración, 3 launcher. |
| `npm run build` | Aprobado; TypeScript y Vite compilaron. |
| `npm run lint` | Aprobado. |
| `dotnet ef migrations has-pending-model-changes ... --no-build` | Aprobado; no hay cambios de modelo pendientes. EF Tools 10.0.9 advierte que el runtime es 10.0.13. |
| `git diff --check` | Aprobado. |
| React Doctor / conectividad | Pendiente: `npm ping --fetch-retries=0 --fetch-timeout=5000` falló con `ENOTFOUND registry.npmjs.org`. No se alteraron dependencias. |

Nota: inicialmente se invocó el comando EF desde `src/frontend`, donde no pudo leer metadatos del proyecto. Se repitió desde la raíz con rutas explícitas y `--no-build`; esa ejecución final sí terminó correctamente.

## Estado de SQLite antes de la reapertura

Lectura SQLite de solo lectura sobre la base temporal, después de las pruebas:

- `integrity_check`: `ok`.
- `foreign_key_check`: 0 errores.
- Historial EF: 14 migraciones, incluyendo `20261120120000_AlertHistoryAppendOnly`.
- Proyecto sintético `STAB-02B.4 Certification`: una fila, ID `2A169DD6-5AA1-497B-AF52-C98348DE0DAA`.
- La consulta usó modo SQLite `read-only` y `query_only=ON`.

## Fases 1 y 2 — Publicación previa y reapertura

La publicación previa se identificó como la misma ruta y el mismo ejecutable registrados para PID `12296` en STAB-02B.4. Su log anterior registró `ready` en `http://127.0.0.1:5191` y después `shutdown-complete`; incluye configuración Production, `wwwroot/index.html`, JS/CSS versionados y runtime autocontenido .NET 10.0.13. No se modificó esa carpeta.

Se reabrió esa versión anterior con `ASPNETCORE_ENVIRONMENT=Production`, `Database:Profile=Personal` y la misma ruta absoluta `C:\Desarrollo\DeveloperControlCenter\.artifacts\stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5\personal.db`. PID `68884` quedó como dueño de `127.0.0.1:5191`.

Solicitudes desde otro proceso, con `curl.exe --noproxy "*"`:

| Solicitud | Resultado |
|---|---|
| `GET /health` | HTTP 200, `{"status":"Healthy"}`. |
| `GET /` | HTTP 200, 568 bytes de HTML React. |
| `GET /api/projects/` | HTTP 200; proyecto `STAB-02B.4 Certification`, ID `2a169dd6-5aa1-497b-af52-c98348de0daa`, aparece una vez. |
| `GET /assets/index-DfeRf0Xi.js` | HTTP 200, 333,898 bytes. |

La base, consultada en modo de solo lectura mientras el host estaba activo, devolvió `integrity_check=ok`, cero errores de `foreign_key_check`, 14 migraciones y una sola fila del proyecto con el ID esperado. Esto certifica la recuperación de los datos tras reiniciar la publicación previa.

## Fase 3 — Cierre manual de la reapertura previa

El usuario confirmó que eligió **Salir** para PID `68884`. Después: el proceso ya no existía, no hubo listener en 5191, el log registró `shutdown-complete` con `sqliteLockHeld=false`, el lock pudo readquirirse/liberarse y SQLite mantuvo `integrity_check=ok`, cero errores FK, 14 migraciones y el proyecto sintético. La confirmación fue manual del usuario; Computer Use no observó la bandeja.

## Fases 4 y 5 — Diagnóstico y publicación limpia

Entorno comprobado:

- SDK .NET: `10.0.402`.
- Fuentes NuGet registradas: `nuget.org` y `Microsoft Visual Studio Offline Packages`.
- Los paquetes de runtime `win-x64` 10.0.13 para .NET, ASP.NET Core y Windows Desktop existen en la caché NuGet local.
- `NuGetAudit` se deshabilitó solo para el restore diagnóstico, sin cambiar configuración global. La conectividad externa a NuGet no se certificó porque las dependencias requeridas estaban disponibles en caché.
- RuntimeIdentifier: `win-x64`; `SelfContained=true`.

En el contexto de ejecución aislado, el restore tradicional falló durante `_GenerateRestoreProjectPathWalk` con tareas MSBuild que terminaron en error sin código NuGet ni mensaje de paquete. El restore con evaluación de grafo estático terminó con código 0. Una prueba de control encontró el mismo aislamiento de loopback: servidor y cliente en el proceso aislado no se conectaban (`curl 7`), mientras que la misma prueba local fuera de ese aislamiento devolvió HTTP 200. La evidencia comparativa atribuye el bloqueo a la capa de ejecución aislada, no a un paquete ausente ni a un fallo de compilación del proyecto.

Fuera del aislamiento, los comandos normales terminaron correctamente:

```powershell
dotnet restore src\DeveloperControlCenter.Launcher\DeveloperControlCenter.Launcher.csproj --runtime win-x64 --verbosity diagnostic -p:NuGetAudit=false
dotnet publish src\DeveloperControlCenter.Launcher\DeveloperControlCenter.Launcher.csproj -c Release -r win-x64 --self-contained true --no-restore -o .artifacts\stab02b5-publish-clean-bac3e10a44e84efc82889226290fa185
```

Restore y publish: código 0, 0 advertencias, 0 errores. La publicación nueva contiene EXE, DLL, deps/runtimeconfig, configuración Production, `wwwroot/index.html` y los assets JS/CSS; runtimeconfig declara `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` y `Microsoft.AspNetCore.App` 10.0.13.

La publicación nueva se inició después de liberar la instancia anterior, manteniendo exactamente la misma SQLite temporal. PID `58388` corresponde al EXE de `.artifacts/stab02b5-publish-clean-bac3e10a44e84efc82889226290fa185` y posee `127.0.0.1:5191`.

Desde otro proceso, la publicación limpia respondió:

| Solicitud | Resultado |
|---|---|
| `GET /health` | HTTP 200, `{"status":"Healthy"}`. |
| `GET /` | HTTP 200, HTML React de 568 bytes. |
| `GET /api/projects/` | HTTP 200; el proyecto sintético y su ID esperado aparecen una vez. |
| `GET /assets/index-DfeRf0Xi.js` | HTTP 200, 333,898 bytes. |

La verificación de solo lectura mientras el host nuevo estaba activo dio `integrity_check=ok`, cero errores FK, 14 migraciones y una sola fila para el ID esperado. El usuario confirmó que eligió **Salir** para PID `58388`. Después, el proceso estaba ausente, no había listener, el log registró `shutdown-complete` con `sqliteLockHeld=false` y el lock se pudo readquirir/liberar. La comprobación SQLite final continuó en `ok`, con cero errores FK, 14 migraciones y una fila sintética con el ID esperado.

## Evidencias

- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-startup.jsonl`: evento final `shutdown-complete`.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/interactive-run.txt`: ruta explícita de la base configurada al iniciar la instancia original.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/reopen-final-http.txt`: PID, dueño del listener y resultados HTTP.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-reopen-final.jsonl`: arranque de la reapertura actual.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/clean-publish-http.txt`: resultados HTTP de la publicación limpia.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-clean-publish.jsonl`: diagnóstico de arranque de la publicación limpia.
- `.artifacts/stab02b5-dotnet-restore-win-x64-diagnostic.log`: restore fallido dentro del aislamiento.
- `.artifacts/stab02b5-dotnet-restore-win-x64-static-graph.log`: restore con grafo estático aprobado.
- `.artifacts/stab02b5-publish-escalated-logs/`: restore y publish limpios aprobados fuera del aislamiento.
- `.artifacts/stab-02b4-db-snapshot.py`: consulta SQLite de integridad, migraciones y proyectos en modo solo lectura.

## Clasificación

**STAB-02B.5: COMPLETO.** La publicación previa y la publicación limpia se iniciaron realmente con la misma base temporal, ambas recuperaron el proyecto vía API sin duplicados y pasaron HTTP e integridad SQLite. Las dos salidas manuales desde la bandeja fueron seguidas por la desaparición del proceso/listener, `shutdown-complete`, liberación del lock y una comprobación final íntegra de la base. La publicación limpia `win-x64` queda certificada por separado con HTTP real.

El diagnóstico encontró que la capa de ejecución aislada causaba los fallos de restore/procesos MSBuild y de loopback; restore y publish normales pasaron fuera de ese aislamiento. React Doctor continúa pendiente por DNS (`ENOTFOUND`), sin bloquear la certificación. No avanzar a STAB-02C sin autorización.
