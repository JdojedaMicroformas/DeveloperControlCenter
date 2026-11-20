# STAB-02B.4 — Certificación Windows de launcher y UI

**Resultado:** PARCIAL. STAB-02B permanece abierto.  
**Rama:** `feature/STAB-01-windows-startup`.  
**Commit de entrada:** `62af92b2b6cb5e86e0172992f36b2b64528a9de3`.  
**main/develop:** sin cambios durante la certificación.  
**Remotos:** ninguno.

## Preparación y aislamiento

Se creó una publicación limpia autocontenida `win-x64` en:

`C:\Users\jdojeda\AppData\Local\Temp\dcc-stab02b4-publish-clean-0fe32169c2d8470fa6e357b2bece2f29`

Antes del inicio se comprobó que 5191 estaba libre. La configuración efectiva fue `ASPNETCORE_ENVIRONMENT=Production`, `Database:Profile=Personal` y la ruta absoluta:

`C:\Desarrollo\DeveloperControlCenter\.artifacts\stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5\personal.db`

La ruta se comparó como texto canónico con `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y era distinta. No se abrió, consultó ni modificó la base Personal predeterminada. La publicación se ejecutó sin credenciales y no se inició una sincronización externa.

## Observaciones interactivas

La instancia publicada abrió Chrome en `http://127.0.0.1:5191/`. En la sesión Windows interactiva se observaron visualmente el dashboard y el inventario; la interfaz cargó estilos y contenido, y la navegación mostró:

- Dashboard con señales locales y cero datos de integración.
- Bandeja de alertas vacía.
- Inventario local vacío antes de crear el dato sintético.
- Sesiones Codex con selector de proyecto y sin repositorios inventariados.
- Jira con `No connection`, sin token ni cuenta configurados.
- GitHub con formulario vacío, sin App ni clave privada configuradas.

Dashboard e inventario tuvieron captura visual durante la observación. Alerts, Codex, Jira y GitHub se inspeccionaron mediante el árbol accesible de la página. No se registró contenido de cuenta de Chrome.

**NO CERTIFICADO:** bandeja del sistema, menú contextual, acción Abrir DCC, acción Salir, desaparición del icono, apertura visual del navegador desde la bandeja, recarga visual de ruta SPA y consola del navegador. La herramienta de escritorio reportó que el usuario la detuvo con Escape; siguiendo esa señal no se enviaron más acciones a la UI. No se reemplazó la prueba de la bandeja por una automatización del host.

La UI usa estado React en memoria para cambiar de sección; los botones de navegación no actualizan la URL. Por ello no se afirma que una ruta de módulo sobreviva a recarga directa. Esa experiencia requiere verificación/aprobación posterior si se espera deep linking.

## Datos y persistencia observados

Desde el formulario de inventario se creó el proyecto sintético `STAB-02B.4 Certification`. `GET /api/projects/` devolvió exactamente ese único proyecto, con `repositoryCount=0`.

Se leyó la base temporal en modo SQLite de solo lectura antes y después de probar una segunda instancia:

- `integrity_check`: `ok`.
- `foreign_key_check`: cero filas.
- Historial: 14 migraciones, mismas IDs antes y después.
- Proyecto sintético: una fila antes y después; sin duplicados.

**NO CERTIFICADO:** cerrar el primer DCC desde la bandeja, reabrirlo y volver a consultar el proyecto. La prueba de persistencia a través de reinicio permanece pendiente. La base temporal sigue abierta por el launcher de PID `12296`; su ruta y PID constan en `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/interactive-run.txt`. No borrar ese directorio mientras la aplicación siga abierta.

## Segunda instancia

Con PID `12296` y listener `127.0.0.1:5191` activos, se ejecutó el mismo EXE como PID `33008` con la misma ruta SQLite temporal. El segundo proceso terminó en código `0`; el proceso primario siguió activo y conservó el listener bajo PID `12296`. El cliente de coordinación retorna cero solo cuando verificó y solicitó abrir la instancia existente. El historial de migraciones e integridad de SQLite permanecieron idénticos antes y después; no se inicializó un segundo host ni hubo migraciones adicionales.

La interacción visual de la pestaña que pudo abrir la segunda instancia quedó **NO CERTIFICADA** porque Computer Use fue detenida antes de inspeccionarla.

## Seguridad local

- Listener observado: `127.0.0.1:5191`, PID `12296`; no hubo listener wildcard `0.0.0.0`.
- Host `evil.example`: HTTP 400.
- Origin `http://evil.example`: HTTP 403.
- `POST /shutdown`: HTTP 405; no existe endpoint remoto de apagado.
- El API permaneció en loopback y no se utilizaron secretos.

## Validaciones

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: aprobado, cero advertencias y errores.
- Suite completa `dotnet test ... -m:1`: 141 pruebas pasaron y una falló al intentar enlazar `127.0.0.1:5191`, ocupado deliberadamente por la sesión interactiva activa (`ProductionLauncherHostTests`).
- Repetición sin ese test: 141/141 aprobadas (41 unitarias, 97 integración, 3 launcher). La prueba excluida no se volvió a ejecutar para no cerrar ni desplazar la instancia que se debe cerrar desde la bandeja.
- `npm run build`: aprobado; JS y CSS de producción generados.
- `npm run lint`: aprobado.
- EF Core `has-pending-model-changes`: sin cambios pendientes; herramienta 10.0.9 frente a runtime 10.0.13.
- `git diff --check`: aprobado.
- React Doctor: no ejecutado; `npm ping --fetch-retries=0 --fetch-timeout=5000` falló con `ENOTFOUND registry.npmjs.org`.

## Evidencia local redactada

- Inicio y ruta efectiva previos al proceso: `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/interactive-run.txt`.
- Segunda instancia e integridad/migraciones antes-después: `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/second-instance.txt`.
- Diagnóstico seguro del launcher: `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-startup.jsonl`.

Los artefactos contienen solo la ruta temporal de esta prueba, IDs/nombres sintéticos, estados del host, migraciones e integridad. No incluyen tokens ni claves.

## Cierre

La conectividad HTTP real de STAB-02B.3 continúa aprobada. Esta ejecución demuestra que la UI publicada carga y navega, que la segunda instancia no inicia otro host y que la base temporal es íntegra con el dato sintético. Sin salida desde la bandeja y reapertura de la instancia primaria no se completa la experiencia de escritorio ni la persistencia tras reinicio. **STAB-02B: PARCIAL, no cerrado.** No avanzar a STAB-02C.
