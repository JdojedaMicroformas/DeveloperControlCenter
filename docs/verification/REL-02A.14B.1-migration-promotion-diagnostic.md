# REL-02A.14B.1 — diagnóstico de SQLite migration promotion

**Estado: PARCIAL; causa raíz pendiente de reproducción controlada.** El incidente y la ruta de fallo están acotados a la fase `Promotion`; la evidencia disponible no identifica todavía la instrucción exacta ni el error original. No se modificó el paquete, el código funcional ni ninguna base del incidente.

## Línea base y alcance

- Rama: `feature/REL-02-integrations-certification`.
- HEAD al iniciar: `a9c93885fe9fd3284ba0b074c182b2974087fd0a`.
- `main`: `b14f3a92b6045910f97b573fe1188ce23437e019`.
- `develop`: `d4cd0e80c8c277504b87d3ccb4aa562cc6918a79`.
- ZIP 0.1.2: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
- ZIP 0.1.3: `756CF6FA33999EB96747004057FF189E2B7967A142D4F28FCF23D8F501B1C5CC`.
- El código bajo `src/` no difiere entre el commit fuente del paquete `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd` y el HEAD de diagnóstico. No se reconstruyeron ni editaron los ZIP.

## Evidencia preservada del incidente original

Directorio local de la corrida: `%TEMP%\DCC-REL-02A-14B-92eaa3117a3a4281bcb954099164fb85`. No se abrió ninguna SQLite del incidente con SQLite, EF Core o el launcher; no se copiaron, renombraron, restauraron ni modificaron.

Inventario observado en el primer examen de directorio:

| Archivo | Tamaño | Hora local observada | Estado conocido |
|---|---:|---|---|
| `personal.db` | 937,984 B | 26/11/2026 09:43 | base fuente de la fixture 0.1.2 |
| `personal.db.backup-…db` | 937,984 B | 26/11/2026 09:45 | backup retenido por el inicializador |
| backup `-shm` | 32,768 B | 26/11/2026 09:45 | sidecar presente |
| backup `-wal` | 0 B | 26/11/2026 09:45 | sidecar presente |
| `personal.db.dcc-…lock` | 0 B | 26/11/2026 09:38 | archivo de lock; tamaño por sí solo no prueba si un handle está abierto |
| `personal.db.staging-…db` | 999,424 B | 26/11/2026 09:45 | staging retenido |
| staging `-shm` | 32,768 B | 26/11/2026 09:45 | sidecar presente |
| staging `-wal` | 0 B | 26/11/2026 09:45 | sidecar presente |

El listado no mostró `personal.db-wal` ni `personal.db-shm` junto a la base fuente. En la revisión anterior se calcularon SHA-256: fuente `083ee2116a95c43aee331b2fa38523c0da345f3019061593c2ce545d7c655c87`; backup `ae7c21af6e94c6bd83b7f2fc40fe896f3f56b6316207a14fdd29bb18c2138b92`; staging `a3f517ba1bd7e4129f4151a35c7f344490e941e0b3e38fb626e1fe26bdba6a6b`. Los hashes distintos no demuestran integridad, equivalencia lógica ni sustitución. No se han recalculado en esta auditoría.

`launcher-startup.jsonl` conserva inicio, fase y tipos de excepción; `summary.json` conserva la salida del runner. La respuesta del intento fue que el PID 31332 terminó antes de `/health`. El log registra `startup-failed` en `host-start`, componente `SQLite migration promotion`, `System.InvalidOperationException`; luego `shutdown-failed` con `Microsoft.Data.Sqlite.SqliteException`, y finalmente `shutdown-complete` con `hostStarted=false`, `hostReady=false`, `sqliteLockHeld=false`. `netstat` no mostró listener en 5191 después. La enumeración de procesos/handles no fue fiable desde el sandbox de Codex, por lo que no se afirma que Restart Manager haya confirmado todos los handles.

## Auditoría del flujo 0.1.3

El `DatabaseMigrationHostedService` del paquete es el mismo código de `src/DeveloperControlCenter.Api/DatabaseMigrationHostedService.cs`:

1. `StartingAsync` (línea 19) valida/prepara el directorio y adquiere el lock SQLite.
2. `StartedAsync` (línea 43) llama `InitializeSafelyAsync` (línea 155). Ante fallo, libera el lock, marca readiness fallida y vuelve a lanzar una excepción genérica sin `InnerException`; la causa queda fuera del log de aplicación.
3. Para un esquema existente, se validan integridad, historial y migraciones aplicadas/soportadas (líneas 158–170). Si hay pendientes, se genera un backup y luego una copia de staging mediante `SqliteDatabaseBackup.CreateConsistentBackupAsync` (líneas 178–194).
4. EF Core migra solo staging; se validan integrity/FK, versión y conservación de cantidades por tabla (líneas 196–212).
5. En `Promotion` (líneas 214–224) se vacían pools, se comprueba ausencia de `-wal`/`-shm` en la base fuente, se valida Windows y se ejecuta `File.Replace(stagingPath, livePath, null, ignoreMetadataErrors: false)`.
6. El `catch` de promoción limpia pools, conserva backup/staging y vuelve a lanzar (líneas 225–235). La limpieza no borra WAL/SHM.

`SqliteDatabaseBackup.CreateConsistentBackupAsync` usa `Microsoft.Data.Sqlite`, `Mode=ReadOnly` para source, `Pooling=False`, `BackupDatabase`, `integrity_check` y `foreign_key_check`; sus conexiones se disponen con `await using`. La conexión de destino se crea como archivo exclusivo. `SqliteDatabasePathResolver` exige rutas absolutas y rechaza reparse points. El migrador usa conexiones `Pooling=False` y dispone sus contextos/conexiones. No hay evidencia de handles retenidos por esos objetos; se necesita el harness para observar el resultado real en Windows.

La etiqueta `Promotion` cubre la barrera de sidecars, el guard de plataforma, `File.Replace` y el hook posterior. Con Production en Windows el fault injector es no-op. El log no incluye la excepción interna/stack, así que no se puede determinar si falló la barrera, `File.Replace` u otra operación de ese bloque. `File.Replace` es un candidato, no una causa demostrada.

### Error secundario posible durante shutdown

`GitHubSyncJobQueue.StopAsync` (`src/DeveloperControlCenter.Api/GitHubSyncJobQueue.cs`, línea 433) ejecuta una consulta a `GitHubSyncJobs` (línea 443) sin verificar readiness/esquema. Esa tabla se crea en la migración `20261125051508_GitHubSyncJobDurability`, posterior al conjunto de 14 migraciones de 0.1.2. Si el host invoca ese `StopAsync` tras fallar el startup sobre una base antigua, el query puede producir una `SqliteException` secundaria. Esto explica plausiblemente el tipo registrado en `shutdown-failed`, pero no se atribuye como origen confirmado sin stack/código de error.

Los schedulers Jira, alertas y GitHub esperan `HostReadiness` antes del trabajo de fondo. Eso reduce la probabilidad de acceso concurrente por esos loops durante la migración, aunque no identifica la excepción de promoción.

## Inspección SQLite y reproducción

No se instaló `sqlite3.exe` ni se abrió la base original. El runner se ejecutó desde PowerShell normal y creó una fixture nueva con el paquete 0.1.2; el usuario seleccionó Exit desde la bandeja. El harness Microsoft.Data.Sqlite abrió esa fixture en modo lectura y pasó sus aserciones previas de integrity=`ok`, cero violaciones FK y 14 migraciones (los valores no llegaron a guardarse en el resumen debido al error siguiente).

El primer harness runtime terminó con `System.TypeLoadException`: buscaba `SqliteDatabaseBackup` en `DeveloperControlCenter.Api`, aunque el tipo está en `DeveloperControlCenter.Infrastructure`. Ocurrió después de las aserciones sobre la fixture y antes de crear la copia online o invocar las migraciones 0.1.3. Por tanto, esta corrida **no reprodujo ni volvió a intentar** la promoción del incidente.

Se corrigió el harness local para cargar el tipo desde el ensamblado Infrastructure del ZIP. El build Release posterior pasó con **0 advertencias y 0 errores**. El siguiente runner crea un GUID nuevo; no reutiliza la fixture que disparó TypeLoadException. El runner consulta propietarios de archivos del incidente con Windows Restart Manager e inventaría metadatos/hash si no detecta owners; no detiene procesos ni abre las bases originales con SQLite. No se compartió un resumen durable de la primera fixture, por lo que se conservan como evidencia únicamente la salida manual recibida y el estado del build corregido.

## Clasificación y próximos pasos

**Causa: todavía indeterminada.** Evidencia concreta: etapa Promotion y tipos de excepción; no hay stack ni códigos SQLite/Win32 del incidente. La integridad y las migraciones de la fuente, backup y staging del incidente permanecen no verificadas. La nueva fixture confirmó el estado de la base 0.1.2 en memoria del harness, pero el resultado no se persistió como artefacto estructurado y no se ejecutó la copia/migración 0.1.3.

1. Ejecutar el runner desde PowerShell normal; aborta si hay DCC/puerto ocupados o si Restart Manager detecta handles sobre el incidente.
2. Crear una fixture completamente nueva con 0.1.2; confirmar 14 migraciones, integrity/FK, proyecto y cierre limpio con Microsoft.Data.Sqlite.
3. Crear mediante SQLite Online Backup una copia diagnóstica, luego ejecutar el inicializador exacto del ensamblado 0.1.3 sobre esa copia.
4. Registrar el primer error interno con tipo, HResult, códigos SQLite/Win32 y métodos del stack; inspeccionar únicamente las copias de fixture.
5. Si el harness falla, determinar el paso exacto dentro de Promotion y separar el eventual error secundario de `StopAsync`. Si pasa, no declarar resuelto: comparar luego con el launcher publicado en una fixture nueva.

No implementar correcciones en este incremento. No reintentar con las bases del incidente ni borrar sidecars. No usar Personal, Credential Manager, GitHub o Jira. No ejecutar las 189 pruebas ni el benchmark.
