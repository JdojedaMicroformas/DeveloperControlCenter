# REL-02A.13.1 — Durabilidad y estabilidad de sincronización GitHub

**Dictamen: PARCIAL**
**Rama:** `feature/REL-02-integrations-certification`
**Commit base:** `7d9899e1b91d6e29e4679d3d60c1b4e122355b25`
**Fecha:** 2026-11-24

## Resultado

Se incorporó un registro durable `GitHubSyncJob` en SQLite. El servidor confirma el registro antes de aceptar una solicitud HTTP 202. La cola acotada en memoria despacha identificadores de esos registros; SQLite conserva el alcance y estado si el proceso cae. Los jobs en `Queued`, `Running` o `CancelRequested` se reconcilian al arrancar como `Interrupted`, sin volver a ejecutar el alcance automáticamente.

La suite completa no quedó certificada en este ciclo. Pasaron pruebas focales de admisión durable/idempotencia/reinicio, cancelación selectiva y migraciones/backup. La corrida del benchmark de 276 repositorios se detuvo después de más de 90 segundos sin resultado; no se cuenta como aprobada. La suite completa se abortó porque VSTest no pudo conectar con testhost tras 90 segundos en los ensamblados UnitTests, IntegrationTests y Launcher.Tests. El benchmark end-to-end está implementado como prueba, pero no tiene mediciones verificadas. Por ello, la certificación queda **PARCIAL**.

## Diseño implementado

### Máquina de estados

`Queued → Running → Succeeded | PartialSuccess | Failed | Cancelled | Interrupted`

`Running → CancelRequested → Cancelled | Interrupted`

La cancelación de un job aún en cola usa una transición condicional `Queued → Cancelled`. El worker solo puede reclamarlo mediante una actualización atómica `Queued → Running`; un registro cancelado o ya reclamado no se ejecuta. `Succeeded`, `PartialSuccess`, `Failed`, `Cancelled` e `Interrupted` son terminales. No existe un estado `WaitingForRateLimit`: se conserva `RateLimitResetAtUtc` como dato de progreso cuando está disponible.

La tabla impone unicidad de clave de idempotencia por instalación y un índice único filtrado que permite un solo job activo por instalación. La admisión se serializa dentro del proceso y valida instalación/proyecto antes de guardar. La capacidad disponible se reserva antes de persistir. Si la escritura falla, no se encola; si el canal deja de admitir el ID después de persistir, el registro se marca `Interrupted` y no se responde 202.

La repetición de una clave con el mismo hash del payload devuelve el mismo job. La misma clave con otro alcance produce HTTP 409. El rechazo por instalación ya activa es 409 y por capacidad agotada es 503. No se persisten credenciales ni tokens.

### Reconciliación de reinicio

- `Queued` sin iniciar: se conserva y se marca `Interrupted`; no hay reintento automático.
- `Running` o `CancelRequested`: el run abierto pasa a `Interrupted`, el alcance afectado conserva sus datos y se marca stale; el job queda terminal `Interrupted` con contadores recuperados.
- Run terminal ya persistido pero job sin transición terminal: el arranque copia el resultado persistido al job.
- Un job sin run sigue disponible para consultar/reintentar explícitamente. La acción de retry crea otro job con una clave nueva o especificada.

Esto evita ejecuciones remotas duplicadas por recuperación automática. No equivale a pruebas de terminación abrupta del proceso en todas las ventanas críticas.

### Progreso

`GitHubSyncRun` persiste totales descubiertos, pendientes, en procesamiento, correctos, fallidos, omitidos y cancelados, solicitudes HTTP, elementos, última actualización, reinicio de rate limit disponible, y repositorio/operación actuales cuando son únicos. Se actualiza por repositorio procesado, no por cada request HTTP. `GitHubSyncJob` conserva la instantánea consultable después del reinicio. El total de reintentos no forma parte del job; la evidencia de intentos y diagnóstico por operación permanece en los registros de operaciones existentes.

## Inventario de endpoints de sincronización

| Flujo | Endpoint(s) | Garantía |
|---|---|---|
| Full y Discovery | `POST /api/github/installations/{id}/sync-jobs/{full\|discover}`; legado `POST .../sync`, `POST .../discover` | Ambos admiten mediante el mismo job durable. Los legados esperan el resultado para conservar su respuesta síncrona. |
| Monitored y Selected | `POST .../sync-jobs/{monitored\|selected}`; legado `POST .../sync-monitored`, `POST .../sync-selected` | Mismo pipeline; el alcance Selected se normaliza y valida. |
| Project | `POST .../projects/{projectId}/sync-jobs`; legado `POST .../projects/{projectId}/sync` | Mismo pipeline y comprobación de existencia local del proyecto. |
| Recuperación seleccionada/individual/stale | `POST .../sync-jobs/{retry-selected\|retry-stale}`, `POST .../sync-jobs/{jobId}/retry`; legados `POST .../repositories/{repoId}/retry`, `POST .../repositories/retry`, `POST .../retry-stale` | Todos delegan a la cola durable; no se encontró ejecución directa desde estos contratos. |
| Estado/control | `GET /api/github/sync-jobs/{jobId}`, `GET .../sync-jobs/active`, `GET .../sync-jobs/latest`, `POST /api/github/sync-jobs/{jobId}/cancel` | Consulta desde SQLite, cancelación condicional y progreso recuperable. |

Los endpoints de catálogo, estado, historial y diagnósticos son lecturas locales. Test Access/configuración no inicia una sincronización de repositorios. La UI actual recupera el job más reciente y consulta su progreso; los contratos legados se conservan por compatibilidad y esperan el mismo pipeline.

## Evidencia y matriz de cierre

| Criterio | Evidencia | Estado |
|---|---|---|
| Persistencia previa al HTTP 202 | `DurableJobAdmissionIsIdempotentAndRestartReconcilesQueuedScopeWithoutExecutingIt`, ejecutada en esta sesión con SQLite temporal: 1/1 aprobada. Verifica 202, clave repetida, conflicto 409 y recuperación `Interrupted` sin llamada remota. | APROBADO, escenario cubierto |
| Contrato HTTP asíncrono y progreso/cancelación consultables | `BackgroundSyncReturnsAcceptedAndExposesQueryableProgressAndCancellation`: aprobada, 1/1. | APROBADO, escenario cubierto |
| Límite de cola y sin aceptación falsa | Código reserva capacidad y persiste antes de encolar; si el canal no acepta, guarda `Interrupted` y devuelve 503. No se obtuvo una ejecución independiente del camino de canal cerrado/lleno en esta certificación. | PARCIAL |
| Exclusión por instalación | Índice SQLite único filtrado y admisión condicional; además se comprueba job activo. No se certificó concurrencia multiproceso de dos hosts (el lock de host existente la impide para la misma base). | APROBADO POR DISEÑO; multiproceso no aplicable con lock |
| Endpoints legados comparten el pipeline | Revisión de rutas en `GitHubEndpoints.cs`; implementación usa `EnqueueAsync` y espera estado terminal. La prueba agregada de todos los endpoints durante esta sesión no concluyó. | NO VERIFICADO EN EJECUCIÓN |
| Progreso durable y reconciliable | Campos de run/job y persistencia por repositorio; compilación Release previa aprobada. Escenarios de progreso detallado no se pudieron ejecutar en la corrida enfocada. | PARCIAL |
| Cancelación antes de iniciar y durante ejecución | Hay cancelación condicional para `Queued`; `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` pasó 1/1. Ventanas de credenciales, gates, HTTP, body, paginación, backoff, rate-limit, transacción y shutdown no se recorrieron todas. | PARCIAL |
| Cierre abrupto en ventanas críticas | Se cubre recuperación de un job pendiente sintético durante reinicio del host; no se ejecutó proceso hijo que termine abruptamente en las cinco ventanas requeridas. | PARCIAL |
| Benchmark end-to-end 276/8, concurrencias 1/2/3/5, 3 repeticiones | Existe `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`, que mide desde HTTP 202 hasta terminal durable, muestrea memoria, cuenta HTTP/concurrencia y valida SQLite por separado. La corrida enfocada no produjo resultado antes del timeout. No se publican métricas. | NO VERIFICADO |
| Migración desde 17 y acumulada desde 14 | `RepositoryMonitoringMigrationPreservesDataAndLeavesExistingRepositoriesUnmonitored` (casos 14, 16 y 17) y `PendingMigrationIsStagedBackedUpAndPreservesExistingRows`: 4/4 pasaron sobre SQLite temporal. No se aplicaron a bases persistentes. | APROBADO EN ESCENARIOS FOCALES; suite global pendiente |
| Secretos y tráfico remoto | Ninguna prueba/certificación de este incremento usó credenciales reales ni GitHub real. El job guarda solo alcance e identificadores. No se encontró evidencia de llamadas remotas de escritura en el pipeline revisado. | APROBADO POR REVISIÓN DE CÓDIGO; en vivo no aplica |

## Migraciones y reversión

Las migraciones de este cambio son `20261125051508_GitHubSyncJobDurability` (18) y `20261125054722_GitHubSyncJobProgressDetails` (19). Se parte de 17 migraciones y el historial acumulado de DCC 0.1.2 parte de 14. No se aplicó ninguna migración a SQLite Personal ni a otra base persistente.

La migración de reversión elimina la tabla de jobs y, por tanto, sus registros; no se debe hacer downgrade esperando conservar historial de jobs. Las bases protegidas deben usar el flujo de copia/staging/promoción ya existente, con respaldo consistente y verificación previa. La compatibilidad de rollback de aplicación después de migrar no se certificó aquí.

## Validaciones ejecutadas

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: aprobado, 0 advertencias y 0 errores.
- Pruebas focales de admisión durable/idempotencia/reinicio (1), contrato HTTP de progreso/cancelación (1), cancelación selectiva (1) y migraciones/backup (4): 7/7 aprobadas en ejecuciones separadas sobre fixtures aislados.
- `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache`: aprobada, 1/1, 13 s.
- Migraciones/backup desde esquemas de 14, 16 y 17 aplicadas a cuatro fixtures aislados: aprobadas, 4/4, 38 s.
- Corrida enfocada con benchmark end-to-end: detenida después de más de 90 s sin resultado. No se cuenta como aprobada.
- Suite completa final (`dotnet test DeveloperControlCenter.sln -c Release --no-build --no-restore -m:1`): abortada; VSTest no conectó con testhost a los 90 s en UnitTests, IntegrationTests y Launcher.Tests. No se obtuvo total de aprobadas.
- Corridas de suite completa anteriores a las últimas correcciones no son evidencia final, pues incluían fallos corregidos posteriormente.
- `npm run build`: aprobado; build Vite de producción.
- `npm run lint`: aprobado, sin diagnósticos.
- `dotnet ef migrations has-pending-model-changes --no-build --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --configuration Release`: aprobado, sin cambios pendientes de modelo.
- Conteo fuente EF: 19 migraciones.
- `git diff --check`: aprobado; únicamente advertencias informativas de normalización LF/CRLF en dos archivos.
- React Doctor: no ejecutable por `ENOTFOUND registry.npmjs.org`; dependencias sin cambios.
- SQLite usada por pruebas: temporal/aislada. No se abrió ni modificó SQLite Personal. Sin GitHub real, credenciales ni escrituras remotas.
- Escaneo de cambios: no hay bases, ZIPs, EXEs, DLLs, PEMs ni `.env`. Un patrón con apariencia de token aparece únicamente como canario sintético dentro del doble HTTP de pruebas, para probar redacción de contenido; no es una credencial. No se encontró marcador de clave privada ni cabecera Bearer.

## Archivos principales

- API/durable queue: `src/DeveloperControlCenter.Api/GitHubSyncJobQueue.cs`, `GitHubEndpoints.cs`, `DatabaseMigrationHostedService.cs`.
- Modelo/contratos: `src/DeveloperControlCenter.Domain/GitHubEntities.cs`, `src/DeveloperControlCenter.Application/GitHub/GitHubContracts.cs`.
- Persistencia/progreso: `src/DeveloperControlCenter.Infrastructure/GitHub/GitHubApplicationService.cs`, `ControlCenterDbContext.cs` y migraciones 18–19.
- UI: `src/frontend/src/features/github/GitHubPage.tsx`, `api.ts`.
- Pruebas: `tests/DeveloperControlCenter.IntegrationTests/GitHubApiTests.cs`, `SqliteSafeStartupTests.cs`.

## Riesgos residuales

1. La suite completa posterior a los cambios debe completarse antes de declarar cerrado el incremento.
2. Benchmark y matriz extensa de cancelación/cierre abrupto carecen de resultado ejecutado.
3. La política de cola durable y reconciliación fue probada para admisión/idempotencia y un job pendiente, pero faltan pruebas específicas de full/closed channel, caída de proceso durante persistencia y concurrencia del benchmark.
4. La reversión de esquema que elimina jobs no conserva ese historial; la ruta segura es restaurar respaldo compatible, no downgrade automático.

**Conclusión:** la persistencia previa a aceptación y la recuperación básica están implementadas y una prueba HTTP/SQLite pasó. Al quedar sin ejecutar el benchmark, los cierres abruptos completos, varias ventanas de cancelación y la suite final completa, REL-02A.13.1 se mantiene **PARCIAL**.

## Addendum REL-02A.13.2 — diagnóstico final

La prueba de admisión durable, idempotencia y reinicio pasó nuevamente en A.13.2 (1/1), así como el contrato HTTP asíncrono (1/1), cancelación selectiva (1/1) y migraciones/backup focales (4/4) en las ejecuciones registradas en el informe A.13.1. Esto no constituye una suite completa. En A.13.2 también pasó una prueba de Launcher mínima; la suite UnitTests no inició ningún test por `SocketException 10013` de testhost. El benchmark persistente 276/8 inició su caso, pero no llegó a terminal en más de 10 minutos y no generó métricas. La matriz completa de cancelación, crash abrupto y migración desde binario anterior sigue sin certificarse. Ver `docs/verification/REL-02A.13.2-github-final-certification.md`.

No hubo cambios funcionales en A.13.2. Dictamen final de certificación: **PARCIAL**, a la espera de ejecutar los comandos en PowerShell normal de Windows y obtener TRX completos.
