# STAB-02B.3 — Conectividad HTTP del launcher publicado

**Resultado:** COMPLETO para arranque y conectividad HTTP del EXE publicado. La bandeja no tuvo certificación visual.  
**Rama:** `feature/STAB-01-windows-startup`.  
**HEAD de entrada:** `2776b932a2e92b59f086c6f9b9fce94f490bf1c8`.  
**main/develop:** sin cambios.  
**Remotos:** ninguno.

## Causa raíz confirmada

El fallo de `curl (7)` de STAB-02B.2 no fue causado por el ciclo de vida de DCC ni por su configuración de Kestrel. Fue causado por la frontera restringida de ejecución usada para aquellas comprobaciones: esa frontera tampoco permitió conectar a un servidor HTTP de control en un proceso hijo.

Se reprodujo en dos contextos con el mismo servidor mínimo de control y el mismo EXE publicado:

- En la ejecución restringida, el control no apareció como listener observable y `curl.exe --noproxy "*"` falló con código 7. DCC informaba `hostReady=true`, `listenerAddresses=["http://127.0.0.1:5191"]` y lock SQLite retenido, pero desde ese contexto tampoco se pudo conectar.
- En ejecución autorizada fuera de esa restricción, el control en `127.0.0.1:53291` respondió HTTP 200 con cuerpo `OK`; después, el EXE DCC aceptó solicitudes de otro proceso en `127.0.0.1:5191`.

Esta comparación separa la limitación del contexto de comandos del comportamiento real del launcher. No se modificó código porque no se encontró un defecto del producto que requiriera corrección.

## Publicación y aislamiento

Se generó una publicación limpia `win-x64`, autocontenida, en:

`C:\Users\jdojeda\AppData\Local\Temp\dcc-stab02b3-publish-clean-9a03e0c199294e3aa337d4cfeab9aa24`

Antes de ejecutar, el puerto 5191 estaba libre. El EXE corrió con `ASPNETCORE_ENVIRONMENT=Production`, `DCC_LAUNCHER_SMOKE_TEST=1`, sin credenciales, y con `Database__PersonalPath` explícito hacia una SQLite exclusiva bajo `.artifacts`. No se usó ni abrió la ruta Personal predeterminada.

## Evidencia HTTP desde otro proceso

Registro con hora local de Windows (`America/Mexico_City`), ejecución certificada:

| Hora local | Comprobación | Resultado |
|---|---|---|
| 23:46:52.498 | PID launcher | `DeveloperControlCenter.Launcher`, PID `78896` |
| 23:46:56.547 | `Get-NetTCPConnection -LocalPort 5191 -State Listen` | `127.0.0.1:5191`, PID `78896`, igual al launcher |
| 23:46:56.756 | `Test-NetConnection 127.0.0.1 -Port 5191` | `True` |
| 23:46:57.345 | `curl.exe --noproxy "*" http://127.0.0.1:5191/health` | código `0`, HTTP `200`, `{"status":"Healthy"}` |
| 23:46:57.436 | `curl.exe --noproxy "*" http://127.0.0.1:5191/` | código `0`, HTTP `200`, HTML de React |
| 23:46:57.597 | GET `/assets/index-DfeRf0Xi.js` | código `0`, HTTP `200`, 333898 bytes |
| 23:47:02–23:47:19 | Muestreo de proceso y listener | launcher activo y listener con PID `78896` en cada muestra |
| 23:47:26.151 | Fin automático del smoke | proceso salió con código `0`, tras 34 s |
| 23:47:27.646 | Revisión posterior | no había listener en el puerto 5191 |

El log seguro del launcher registró `ready` con host iniciado/listo, dirección loopback y `sqliteLockHeld=true`; después registró `shutdown-complete` con host detenido, sin direcciones y `sqliteLockHeld=false`. No se eliminaron archivos SQLite ni se terminaron procesos ajenos.

Evidencia local generada:

- `.artifacts/stab-02b3-runtime-cert-5360c5704a724e5b97557727c1f48265/connectivity-run.txt`
- `.artifacts/stab-02b3-runtime-cert-5360c5704a724e5b97557727c1f48265/launcher-startup.jsonl`
- `.artifacts/stab-02b3-runtime-elevated-81df76b5d9144ef5a8bcf35730308464/connectivity-run.txt` (primera pasada elevada)
- `.artifacts/stab-02b3-runtime-5a46d2da4f4d46279b2fd03d8cd2c6b3/connectivity-run.txt` (pasada restringida)

Los logs de diagnóstico omiten mensajes de excepciones, secretos, contenido SQLite, cuerpos HTTP y cadenas de conexión. Los archivos de respuesta HTTP sintéticos se mantuvieron solo bajo `.artifacts`.

## Estado de host y orden de vida

La publicación alcanzó `ready` unos 3 s después del inicio. `Application.Run` mantuvo la instancia activa durante la ventana de pruebas; el modo smoke suprimió la apertura del navegador y cerró el contexto de bandeja tras 30 s. El shutdown cerró el host de forma coordinada, liberó el lock de SQLite y retiró el listener. No se detectó excepción silenciosa en el log seguro. OpenAPI no se expuso en Production según la prueba de host automatizada ya existente.

## Validación visual y límites

La comprobación HTTP del EXE queda certificada. La bandeja y la ventana del navegador predeterminado no fueron observadas ni manipuladas visualmente: el smoke evita abrir el navegador y se cierra automáticamente. Esto no se reporta como certificación interactiva de escritorio.

La base temporal fue creada únicamente para esta ejecución. El valor de `Database__PersonalPath` apuntó a `.artifacts`; la ruta de la base Personal predeterminada no se consultó.

## Validaciones

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: aprobado, cero advertencias y cero errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build -m:1`: 142/142 (41 unitarias, 98 integración, 3 launcher).
- `npm run build`: aprobado; generó `index-DfeRf0Xi.js` y `index-BzPiz-68.css`.
- `npm run lint`: aprobado.
- EF Core `has-pending-model-changes`: no hay cambios del modelo pendientes; la herramienta 10.0.9 advirtió que el runtime es 10.0.13.
- `git diff --check`: aprobado.
- `npm ping --fetch-retries=0 --fetch-timeout=5000`: no resolvió `registry.npmjs.org` (`ENOTFOUND`); React Doctor no se ejecutó ni se alteraron dependencias.

No se modificó código fuente; los cambios de esta sesión son documentación de certificación y checkpoint local.

## Conclusión

STAB-02B.3 se clasifica **COMPLETO** para la conectividad HTTP del launcher publicado: listener loopback con PID coincidente, `Test-NetConnection` satisfactorio, `/health`, HTML React y asset JS respondieron desde otro proceso y el cierre liberó puerto y lock. La certificación visual de la bandeja permanece pendiente por separado. No avanzar a STAB-02C sin autorización.
