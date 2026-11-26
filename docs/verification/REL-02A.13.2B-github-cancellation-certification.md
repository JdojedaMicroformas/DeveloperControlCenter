# REL-02A.13.2B — Certificación de cancelación GitHub

**Dictamen: COMPLETO para las 13 ventanas de cancelación**
**Rama:** `feature/REL-02-integrations-certification`
**Base inicial:** `2272bb61fa6bd35931e569ae8aedc1457b622fec`
**Fecha:** 2026-11-25

## Resumen

El trabajo previo añadió nueve pruebas focales y reutilizó una prueba de cancelación parcial: **10/10 aprobadas**. Este cierre agregó pruebas deterministas para CANCEL-09 y CANCEL-10; IntegrationTests ejecutó **14/14 casos de cancelación aprobados**, y la integración de cierre del runtime ejecutó **1/1 aprobada**, todas con SQLite temporal, GitHub simulado y credenciales sintéticas.

La prueba de carrera reveló que la API aceptaba cancelar después de que el run y su caché ya estaban confirmados, aunque la fila durable del job aún aparecía `Running`. Se corrigió la respuesta para rechazar esa cancelación tardía con HTTP 409; el job termina `Succeeded`. No se cambió la concurrencia ni se agregaron servicios o conexiones externas.

Se certificaron la espera de un escritor SQLite, la cancelación cooperativa durante el commit de una transacción y el cierre del `LauncherRuntime` con un worker activo. No se usó una sincronización remota real ni la bandeja interactiva. El benchmark y la suite .NET acumulada no se ejecutaron, conforme a las restricciones.

## Matriz CANCEL-01 a CANCEL-13

| ID | Prueba y barrera | Estado terminal esperado | Observado y assertions | Resultado |
|---|---|---|---|---|
| CANCEL-01 | `QueuedJobCanBeCancelledBeforeWorkerReadWithoutRemoteRequests`; `WorkerReadyBeforeRead` | `Cancelled` antes de consumo | HTTP cancel 204; remoto recibió 0 solicitudes; job terminal `Cancelled` | APROBADO |
| CANCEL-02 | `CancellationDuringCredentialReadIsPropagatedWithoutRemoteRequest`; FakeKeyStore con `TaskCompletionSource` | `Cancelled` | Lectura de credencial recibió cancelación; 0 solicitudes remotas; terminal observado | APROBADO |
| CANCEL-03 | `CancellationWhileWaitingForSharedHttpGateDoesNotConsumePermit`; semáforo global en capacidad 1 | Cancelación del segundo cliente | Segundo token cancelado mientras espera; primer y tercer trabajo terminan; permiso reutilizable | APROBADO |
| CANCEL-04 | `CancellationDuringHttpRequestDoesNotRetryAndReleasesPermit`; handler bloqueado por token | Cancelado sin reintento | Un único GET; `OperationCanceledException`; solicitud posterior usa el permiso | APROBADO |
| CANCEL-05 | `CancellationDuringResponseBodyReadDisposesResponseAndReleasesPermit`; contenido simulado bloqueado durante buffer | Cancelado y recursos liberados | Una solicitud; cancelación durante serialización/lectura; petición posterior termina | APROBADO |
| CANCEL-06 | `CancellationBetweenPagesDoesNotRequestFurtherPages`; segunda página bloqueada | Cancelado antes de continuar | Dos solicitudes (primera y segunda iniciada); no se solicitan páginas posteriores | APROBADO EN CLIENTE; integración de caché incompleta |
| CANCEL-07 | `CancellationDuringRetryBackoffStopsBeforeAnotherHttpAttempt`; `ControlledTimeProvider` | Cancelado durante backoff | El timer virtual se crea; se cancela; permanece un solo GET | APROBADO |
| CANCEL-08 | `CancellationDuringRateLimitWaitStopsBeforeAnotherHttpAttempt`; respuesta 429 y timer virtual | Cancelado durante espera rate limit | Timer de espera creado; cancelación propagada; un solo GET | APROBADO |
| CANCEL-09 | `CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission`; `BEGIN IMMEDIATE` y barrera de comando | Sin escrituras de caché posteriores a observar cancelación | Reserva nativa de escritor de SQLite; caché y `LastSuccessfulSyncAtUtc` intactos; run/job terminal Cancelled; sync posterior pudo escribir; `integrity_check=ok`, FK vacías | APROBADO; no existe un semáforo de escritura de aplicación adicional |
| CANCEL-10 | `CancellationDuringSqliteCommitRollsBackUncommittedCacheChanges`; interceptores de comando y `TransactionCommittingAsync` | Rollback si cancelación gana antes del commit | Barrera confirma transacción EF abierta con escritura `GitHubItems` pendiente; item sintético ausente tras cancelación; caché/hash y fecha de éxito previos conservados; sync posterior exitoso; integridad/FK válidas | APROBADO |
| CANCEL-11 | `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` | `Cancelled`, caché anterior stale conservada | Run `Cancelled`, sync no activa, repositorios previos siguen stale; prueba existente ejecutada nuevamente | APROBADO |
| CANCEL-12 | `RuntimeExitStopsActiveGitHubWorkerReleasesDatabaseLockAndRestartsWithoutResume`; `LauncherRuntime.StopAsync` | Detener admisión, cerrar controladamente y no dejar jobs activos huérfanos | Con host en cierre, un nuevo enqueue es rechazado antes de persistirse; worker activo cancelado; lock liberado; reinicio conserva job terminal y no reanuda acceso remoto; integridad/FK válidas | APROBADO; sin observación visual de la bandeja |
| CANCEL-13 | `CancellationRacingWithTerminalPersistenceProducesOneCoherentTerminalState`; barrera después de persistir resultados | Cancelación tardía rechazada; terminal único | Inicialmente el endpoint devolvía 204 y luego el job era `Succeeded`. Corrección: ahora HTTP 409 si el run ya es terminal; job conserva `Succeeded`; 0 jobs no terminal | APROBADO tras corrección |

En CANCEL-06 la prueba acredita que no se solicita una página posterior tras la cancelación. La prueba es de transporte; no valida dentro de la misma barrera una marca de completitud de caché.

## Ejecución reproducible

Comando de regresión ejecutado desde PowerShell en la raíz del repositorio:

```powershell
dotnet test tests/DeveloperControlCenter.IntegrationTests/DeveloperControlCenter.IntegrationTests.csproj -c Release --no-restore --filter "FullyQualifiedName~CancellationWhileWaitingForSharedHttpGate|FullyQualifiedName~CancellationDuringHttpRequest|FullyQualifiedName~CancellationDuringResponseBodyRead|FullyQualifiedName~CancellationBetweenPages|FullyQualifiedName~CancellationDuringRetryBackoff|FullyQualifiedName~CancellationDuringRateLimitWait|FullyQualifiedName~QueuedJobCanBeCancelled|FullyQualifiedName~CancellationDuringCredentialRead|FullyQualifiedName~CancellationRacingWithTerminalPersistence|FullyQualifiedName~CancelledSelectiveRecoveryRecordsCancelled" --logger "console;verbosity=normal"
```

Resultado histórico de esa corrida: **10 totales, 10 correctas, 0 fallidas**, 13.08 s. Para el cierre se ejecutó `dotnet test tests/DeveloperControlCenter.IntegrationTests/DeveloperControlCenter.IntegrationTests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Cancel|FullyQualifiedName~Cancellation"`: **14 totales, 14 correctas, 0 fallidas**, 30 s. La prueba `RuntimeExitStopsActiveGitHubWorkerReleasesDatabaseLockAndRestartsWithoutResume` se ejecutó aparte en `DeveloperControlCenter.Launcher.Tests`: **1/1 aprobada**, 8 s. Se reejecutó el caso del harness abrupto afectado por el nuevo hook, con `DisplayName~CancelSignalledBeforePersistence`: **1/1 aprobado**, 18 s. `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: **aprobado, 0 advertencias, 0 errores**. Las pruebas HTTP/API emplean archivos únicos de Testing bajo `%TEMP%`, remotos falsos, credenciales PEM generadas en memoria e inyectores/barreras registrados solo en Testing. No se accedió a SQLite Personal, GitHub real, credenciales reales, benchmark, launcher Personal ni servidores externos.

La exploración histórica de cierre con host de pruebas observó errores de ciclo de vida y no se cuenta como evidencia. La prueba nueva ejercita el método `LauncherRuntime.StopAsync` usado por el launcher, construye el host real de API/Kestrel en Testing y cancela un worker activo con un remoto bloqueante. No ejecuta la UI de bandeja ni afirma certificación visual.

La prueba de runtime encontró que la cola marcaba `_isStopping` pero `EnqueueAsync` no rechazaba nuevas admisiones. Se corrigió: la cola ahora devuelve `GitHubSyncQueueFullException` con mensaje de cierre antes de persistir un job; el endpoint existente traduce esa respuesta a HTTP 503. La barrera Testing-only mantiene el apagado detenido el tiempo suficiente para verificar que el enqueue concurrente no crea otro registro.

## Cambios

- `GitHubSyncJobQueue.CancelAsync`: detecta un run durable terminal posterior al inicio del job y rechaza una cancelación que ya no puede detener el trabajo.
- `GitHubApiTests`: pruebas de cola, credenciales, carrera terminal y FakeKeyStore bloqueable.
- `GitHubRemoteClientTests`: pruebas de semáforo, envío, cuerpo, paginación, backoff y rate limit con barreras/tiempo virtual.

Nuevas: 9. Reutilizadas y ejecutadas: 1. Corrección funcional: 1 (cancelación tardía en carrera terminal).

## Validaciones y límites

- Pruebas focales iniciales: **10/10 aprobadas**.
- Cierre de regresión de cancelación IntegrationTests: **14/14 aprobadas**.
- Integración LauncherRuntime de cierre y rechazo de nuevas admisiones: **1/1 aprobada**.
- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: aprobado, 0 advertencias y 0 errores.
- Suite completa .NET: **diferida** a REL-02A.13.2C; no ejecutada.
- Benchmark durable: **no repetido**.
- React y EF Core: **no ejecutados**. El runtime del launcher se ejercitó mediante la prueba focal indicada; la UI visual no se ejecutó.
- `git diff --check`: pendiente de la comprobación final previa al commit.

**Dictamen COMPLETO para CANCEL-01 a CANCEL-13.** CANCEL-06 acredita que el cliente no pide páginas posteriores, aunque no instrumenta una marca de caché dentro de esa misma prueba. CANCEL-12 cubre el apagado del runtime real del launcher con host y worker activos; la bandeja no se observó visualmente. La regresión acumulada y el benchmark quedan para 13.2C y no forman parte de este cierre focalizado.
