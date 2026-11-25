# REL-02A.13.2B — Certificación de cancelación GitHub

**Dictamen: PARCIAL**
**Rama:** `feature/REL-02-integrations-certification`
**Base revisada:** `1ff4deefad667c2bec6eef1d5971f0b0da6f1d33`
**Fecha:** 2026-11-25

## Resumen

Se añadieron nueve pruebas focales nuevas, se reutilizó una prueba de cancelación parcial y se ejecutaron las diez en SQLite temporal y con GitHub simulado: **10/10 aprobadas**. La cobertura aprobada alcanza las ventanas de cola, credenciales, semáforo HTTP, solicitud, cuerpo, paginación, backoff, rate limit, procesamiento parcial y carrera de finalización.

La prueba de carrera reveló que la API aceptaba cancelar después de que el run y su caché ya estaban confirmados, aunque la fila durable del job aún aparecía `Running`. Se corrigió la respuesta para rechazar esa cancelación tardía con HTTP 409; el job termina `Succeeded`. No se cambió la concurrencia ni se agregaron servicios o conexiones externas.

Las ventanas de espera de escritura SQLite, cancelación dentro de transacción y cierre ordenado del host durante esa transacción no quedaron certificadas. Una exploración de cierre encontró excepciones de ciclo de vida del proveedor/worker y un fallo al reiniciar el host temporal; no se conservó una prueba aprobada ni se dejó una corrección de apagado sin certificar. El benchmark y la suite .NET acumulada no se ejecutaron, conforme a las restricciones.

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
| CANCEL-09 | Cancelación durante espera de acceso al escritor SQLite | Sin escrituras tras cancelación | No hay un gate coordinado de escritura SQLite dedicado en el código; no se certificó contención real de escritor | NO VERIFICADO |
| CANCEL-10 | Cancelación dentro de transacción SQLite abierta | Rollback o commit atómico | Los tests de crash existentes validan terminación abrupta, no cancelación cooperativa. La prueba aislada de cancelación transaccional no concluyó con reinicio limpio | NO VERIFICADO; exploración fallida |
| CANCEL-11 | `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` | `Cancelled`, caché anterior stale conservada | Run `Cancelled`, sync no activa, repositorios previos siguen stale; prueba existente ejecutada nuevamente | APROBADO |
| CANCEL-12 | Cierre ordenado del host durante sincronización transaccional | Sin jobs activos huérfanos tras reinicio | No certificado. La exploración aislada falló durante cierre/reinicio en el host de pruebas; no se afirma equivalencia con certificación del launcher Windows | NO VERIFICADO |
| CANCEL-13 | `CancellationRacingWithTerminalPersistenceProducesOneCoherentTerminalState`; barrera después de persistir resultados | Cancelación tardía rechazada; terminal único | Inicialmente el endpoint devolvía 204 y luego el job era `Succeeded`. Corrección: ahora HTTP 409 si el run ya es terminal; job conserva `Succeeded`; 0 jobs no terminal | APROBADO tras corrección |

En CANCEL-06 la prueba de transporte acredita que no hay solicitudes posteriores a la cancelación; la marca de completitud de caché se cubre mediante el flujo parcial existente, pero no se conectó a esta barrera específica. Por ello la fila no afirma una prueba de caché end-to-end.

## Ejecución reproducible

Comando ejecutado desde PowerShell en la raíz del repositorio:

```powershell
dotnet test tests/DeveloperControlCenter.IntegrationTests/DeveloperControlCenter.IntegrationTests.csproj -c Release --no-restore --filter "FullyQualifiedName~CancellationWhileWaitingForSharedHttpGate|FullyQualifiedName~CancellationDuringHttpRequest|FullyQualifiedName~CancellationDuringResponseBodyRead|FullyQualifiedName~CancellationBetweenPages|FullyQualifiedName~CancellationDuringRetryBackoff|FullyQualifiedName~CancellationDuringRateLimitWait|FullyQualifiedName~QueuedJobCanBeCancelled|FullyQualifiedName~CancellationDuringCredentialRead|FullyQualifiedName~CancellationRacingWithTerminalPersistence|FullyQualifiedName~CancelledSelectiveRecoveryRecordsCancelled" --logger "console;verbosity=normal"
```

Resultado real: **10 totales, 10 correctas, 0 fallidas**, 13.08 s. La compilación del proyecto IntegrationTests y sus dependencias `Release` terminó sin errores. Las pruebas HTTP/API emplean `TestingSqliteDatabase` con archivos únicos bajo `%TEMP%`, un `FakeRemote`, credenciales PEM generadas en memoria y barreras `TaskCompletionSource`. No se accedió a SQLite Personal, GitHub real, credenciales reales, benchmark, launcher Personal ni servidores externos.

El experimento de CANCEL-12 no forma parte del total aprobado. Ejecutó host y base temporales; observó un `ObjectDisposedException` dentro de `GitHubSyncJobQueue.StopAsync` al coordinar cierre y una excepción de inicialización en fase `Schema` durante el intento de reinicio. La evidencia disponible no permite atribuir una causa raíz con suficiente certeza ni certificar recuperación. El cambio experimental del orden de cierre se revirtió; el código actual de cola conserva su comportamiento anterior.

## Cambios

- `GitHubSyncJobQueue.CancelAsync`: detecta un run durable terminal posterior al inicio del job y rechaza una cancelación que ya no puede detener el trabajo.
- `GitHubApiTests`: pruebas de cola, credenciales, carrera terminal y FakeKeyStore bloqueable.
- `GitHubRemoteClientTests`: pruebas de semáforo, envío, cuerpo, paginación, backoff y rate limit con barreras/tiempo virtual.

Nuevas: 9. Reutilizadas y ejecutadas: 1. Corrección funcional: 1 (cancelación tardía en carrera terminal).

## Validaciones y límites

- Pruebas focales de cancelación: **10/10 aprobadas**.
- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: **aprobado**, 0 advertencias y 0 errores.
- `dotnet test` focal IntegrationTests: **10/10 aprobadas**.
- Suite completa .NET: **diferida** a REL-02A.13.2C; no ejecutada.
- Benchmark durable: **no repetido**.
- React, EF Core y launcher: **no ejecutados**, fuera del alcance de esta modificación backend.
- `git diff --check`: aprobado después de actualizar código y documentación; sin salida ni errores.

**Dictamen PARCIAL:** quedan sin prueba aprobada CANCEL-09, CANCEL-10 y CANCEL-12; CANCEL-06 solo se certifica a nivel del cliente de transporte. La regresión acumulada queda para 13.2C.
