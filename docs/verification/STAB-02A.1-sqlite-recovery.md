# STAB-02A.1 — Certificación de promoción y recuperación SQLite

**Resultado: PARCIAL.** La promoción con `File.Replace`, los seis puntos de fallo y la recuperación en Windows se certificaron en fixtures temporales. La creación de un symlink real fue intentada sin elevación y Windows respondió `IOException`; por ello no se presenta como una prueba real aprobada. No se modificó la base Personal real.

## Entorno y aislamiento

- Windows x64, .NET SDK 10 y SQLite mediante Microsoft.Data.Sqlite.
- Rama `feature/STAB-01-windows-startup`, base inicial `f6c9b13`.
- Cada fixture usa un directorio temporal GUID. El proceso hijo recibe únicamente `ASPNETCORE_ENVIRONMENT=Testing`, `Database:Profile=Testing` y rutas absolutas dentro de ese directorio.
- Los procesos hijos se terminaron desde la prueba padre; nunca se terminó `testhost` ni el proceso principal de pruebas como parte de la inyección.
- No se abrieron ni aplicaron migraciones a Personal o Development. No se ejecutó SQL Server.

## Fixture de promoción

Se creó una base con migraciones hasta `20261118023917_InventoryFoundation`, una instancia sintética `Project`, un `Repository` relacionado por FK, y una descripción de proyecto cuyo SHA-256 se valida al leer. La migración pendiente añade las migraciones restantes hasta el esquema del binario.

La prueba verificó antes y después `PRAGMA integrity_check`, `PRAGMA foreign_key_check`, el número de migraciones, la relación Project/Repository y el hash SHA-256 del contenido esperado. La promoción real de `File.Replace` se completó en Windows. Después se cerraron los contextos y se reinició el host HTTP; `GET /health` respondió exitosamente. El backup de la base legacy permaneció disponible.

## Fallos controlados y caídas de proceso

Los puntos están habilitados exclusivamente por `TestingSqliteStartupFaultInjector` cuando entorno y perfil son Testing. `Throw` lanza una excepción controlada. `Pause` crea una señal en el directorio temporal y bloquea el proceso hijo para que el padre lo termine abruptamente.

El punto `DuringBackup` se inyecta después de crear exclusivamente el destino y antes de abrir las conexiones/copy pages de SQLite. Así se certifica el estado ante interrupción al preparar la operación de backup (destino vacío), pero no se terminó el proceso dentro de la llamada nativa `SqliteConnection.BackupDatabase`. Esta ventana de copia intermedia queda pendiente; no se declara certificada como interrupción a mitad de páginas.

| Punto | Estado de la base activa tras interrupción | Backup/staging | Recuperación verificada |
|---|---|---|---|
| Antes del backup | Esquema legacy, integridad y datos intactos | Ninguno | Reinicio y migración completados |
| Durante el backup | Esquema legacy, integridad y datos intactos | En caída abrupta queda un destino vacío/parcial; no se considera backup válido. En excepción controlada, se limpia solo el destino parcial recién creado | Reinicio creó un backup nuevo y migró |
| Durante la migración de staging | Esquema legacy intacto | Backup válido; staging se reabrió y SQLite recuperó su transacción | Reinicio y migración completados |
| Después de validar staging | Esquema legacy intacto | Backup legacy válido y staging con esquema completo | Reinicio y migración completados |
| Antes de `File.Replace` | Esquema legacy intacto | Backup legacy válido y staging con esquema completo | Reinicio y migración completados |
| Después de `File.Replace` | Esquema nuevo íntegro; datos y relación FK conservados | Backup legacy válido; staging ya se promovió | Reinicio no generó backup innecesario y `/health` respondió |

Las excepciones controladas pasaron **6/6** escenarios. Las interrupciones abruptas en proceso hijo pasaron **6/6**. Cada estado se reabrió en SQLite y se verificaron integridad y datos; el host se reinició después de cada escenario. La comprobación de contenido compara SHA-256 calculado de los bytes UTF-8 del campo recuperado con el hash esperado.

La prueba de migración incompatible existente también confirmó que el hash de la base activa no cambia y que backup/staging se conservan. La promoción ocurre únicamente después de validar el staging; si el fallo es posterior a `File.Replace`, el host no informa éxito, pero el reinicio detecta una base ya actualizada y continúa.

## WAL y conexiones abiertas

- Se creó una base WAL con transacción confirmada y se verificó que online backup contiene el registro.
- Con una conexión externa manteniendo `-wal` y `-shm`, el proceso creó y migró un staging independiente, validó la relación/data, y bloqueó la promoción.
- La prueba comprobó que ambos sidecars seguían presentes y que el backup/staging eran legibles. El código no borra `-wal` ni `-shm` manualmente.
- Al cerrar la conexión externa, el siguiente intento de inicio volvió a detectar sidecars (SQLite puede reabrirlos en una base WAL) y se bloqueó de forma segura; la base original continuó íntegra en esquema legacy. No se intentó borrar sidecars; recuperar en una ruta nueva mediante online backup es la opción segura documentada.

## Permisos y rutas

- Se verificó que el perfil Personal mantiene el nombre `personal.db`, pero con LocalAppData temporal inyectado; el test creó solo el directorio y no creó la base.
- Directorio inválido (un archivo ocupando el lugar del padre): el inicio falla antes de crear/modificar la base y conserva el archivo fixture.
- Symlink real: se intentó `Directory.CreateSymbolicLink` sin privilegios administrativos. Windows denegó la operación con `IOException`. El caso no se cuenta como aprobado; la validación de rutas sintéticas permanece en la suite.
- ACL real de solo lectura: no se modificaron ACL de Windows ni se intentó elevar permisos en esta certificación. Se mantiene como limitación pendiente.

## Recuperación manual

1. Cerrar DCC y esperar que el proceso API termine y libere el lock.
2. Elegir un archivo `*.backup-<UTC>-<GUID>.db`; no confiar en un `.staging-*` ni en un backup vacío dejado por una caída durante la copia.
3. Validar el candidato en solo lectura: `integrity_check` debe dar `ok`, `foreign_key_check` no debe devolver filas, el historial debe corresponder a una migración conocida y deben verificarse registros esperados. Si `sqlite3.exe` ya está disponible, puede usarse con `-readonly`; no instalar herramientas como parte de esta operación.
4. Crear una ruta destino nueva e inexistente mediante SQLite online backup (por ejemplo, `.backup '<destino-nuevo>'` desde la CLI SQLite abierta en solo lectura). No copiar el `.db` con Explorer si puede haber WAL/SHM.
5. Repetir integridad, claves foráneas, historial y verificación de datos en el destino. Conservar el backup fuente y la base anterior.
6. Arrancar API apuntando temporalmente al nuevo destino (`ASPNETCORE_ENVIRONMENT=Production`, `Database:Profile=Personal`, `Database:PersonalPath=<ruta-nueva>`, `ASPNETCORE_URLS=http://127.0.0.1:5191`). Consultar `GET http://127.0.0.1:5191/health` y verificar datos de proyecto.
7. No sustituir la base anterior durante la verificación. Si se decide cambiar la ruta activa, detener DCC primero y conservar la base anterior con nombre distinto.

La aplicación no restaura automáticamente ni borra backups, bases o sidecars.

## Validaciones

Resultados finales:

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: correcto, 0 advertencias y 0 errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-restore -m:1`: 133 pruebas aprobadas (41 unitarias, 92 integración), sin fallas.
- Las excepciones controladas: 6/6; las caídas abruptas del proceso hijo: 6/6.
- `dotnet ef migrations has-pending-model-changes`: modelo al día, sin cambios pendientes; EF CLI 10.0.9 advierte que el runtime es 10.0.13.
- La herramienta EF no se actualizó globalmente como parte de STAB-02A.1.
- `git diff --check`: sin errores de whitespace. Los avisos CRLF son los atributos de fin de línea de Git para el working copy.
