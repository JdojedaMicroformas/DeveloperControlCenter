# REL-02A.14D.2A — Consistencia durable de cancelación SQLite

Fecha: 2026-11-30, America/Mexico_City. Rama: `feature/REL-02-integrations-certification`.

## Diagnóstico

La línea base `8366bbb` conserva GH-DEF-01 (`6f7c1bd`). El informe 14D.2 documentó una captura de SQLite `BUSY` primario 5 al guardar el run `Cancelled`. En la traza, el evento de cancelación de EF ya no tenía una transacción de caché activa. El elemento sintético no confirmado quedó fuera de la base. El servicio reutilizaba su contexto para el segundo guardado mientras el endpoint intentaba persistir `CancelRequested` en otra conexión del mismo archivo. Eran dos rutas de escritura concurrentes y ninguna coordinaba el par Job/Run. El holder exacto del lock del incidente, así como la presencia de un escritor de otra tarea local, no quedaron medidos. El fixture original no abrió un escritor externo controlado. Las pruebas nuevas sí utilizan una segunda conexión con `BEGIN IMMEDIATE`, y separan ese caso tanto del rollback del contexto propio como del conflicto entre dos solicitudes HTTP.

Antes, `GitHubApplicationService.SynchronizeCoreAsync` intentaba persistir el run dentro del catch de cancelación. Un `DbUpdateException` en ese catch saltaba al catch general de `GitHubSyncJobQueue.ProcessAsync`. `CompleteFromRunAsync` escribía `Failed/Persistence` en Job y podía dejar el run `Running`. Si, en cambio, se guardaba primero Run y fallaba la escritura de Job, el par quedaba incoherente en el otro sentido.

## Corrección

1. `GitHubEndpoints.MapGitHubEndpoints` delega al `CancelAsync` de la cola. Un job en cola se cancela en SQLite directamente. Para un job activo, la cola comprueba si el run ya terminó, señala primero el token enlazado y luego intenta persistir la solicitud. Esto permite que EF revierta antes la escritura de caché. Dos solicitudes que coinciden pueden reconocer la misma intención durable. Un intento posterior al estado terminal recibe 409. El 204 acredita que hay intención o cancelación registrada. Si el almacenamiento no permite confirmarla, responde 503.
2. `SynchronizeCoreAsync` lanza `GitHubSyncCancellation` con el identificador del run, la cancelación original y, para Discovery, las operaciones aún en memoria. Su transacción implícita se revierte al fallar el guardado. `ProcessAsync` cierra el scope de ejecución de manera asíncrona antes de abrir el contexto terminal. Para Full se recarga el progreso confirmado. Para Discovery se añaden el contador y el detalle en la misma unidad de trabajo, con copias nuevas de cada diagnóstico en los reintentos.
3. `FinalizeCancellationAsync` toma la reserva de escritura SQLite antes de leer los estados y guarda Job y Run juntos en una transacción. Si encuentra un run ya terminal lo conserva y refleja ese estado en el job. El contexto se dispone antes de liberar admisión. `WriteJobStateAsync` utiliza un contexto nuevo por intento, un máximo de tres intentos, un segundo de espera del proveedor por comando de esta ruta, pausas de 75 y 150 ms y un presupuesto cooperativo de cinco segundos. Solo reintenta `SQLITE_BUSY` primario 5, incluidos sus códigos extendidos. `SQLITE_LOCKED` primario 6 puede indicar un lock lógico y no se reintenta en la aplicación. Se conserva la primera excepción en la excepción de persistencia y se registran únicamente tipo y códigos. Los límites no modifican los timeouts de las demás operaciones de SQLite.
4. Cuando no se puede confirmar el cierre, el par queda disponible para `DatabaseMigrationHostedService.MarkInterruptedGitHubRunsAsync`. El inicio siguiente marca la ejecución interrumpida y reconcilia el job con su run. No se hace una escritura terminal de Job por separado ni se reejecuta GitHub. Mientras la base no pueda confirmar el cambio, un trabajo pendiente puede impedir otra admisión para esa instalación hasta la reconciliación.
5. `StopAsync` cierra la admisión y drena los workers por su token de host antes de revisar trabajos en cola. Si no quedan trabajos en memoria, no abre otro contexto. Los trabajos que no alcanza a cerrar permanecen disponibles para la reconciliación de inicio. Se preserva la exclusión por instalación y la concurrencia configurada.
6. La proyección terminal de un run ya confirmado a su Job usa esa misma escritura acotada. Si el trabajo posterior a una cancelación ya confirmó su caché y su Run, se reintenta únicamente el guardado del resumen. Si se agota, el inicio reconcilia el resultado ya confirmado. El worker no sustituye el resumen por `Failed/Persistence` en ese caso. Esta ruta no cambia la ejecución remota ni reescribe Run.

Archivos de producto: `GitHubEndpoints.cs`, `GitHubSyncJobQueue.cs`, `GitHubSyncJobQueue.Cancellation.cs`, `GitHubApplicationService.cs`, `GitHubSyncCancellation.cs` y puntos internos de prueba en `GitHubSyncTestHook.cs`. Pruebas en `GitHubApiTests.cs`. El esquema sigue en 19 migraciones. La base Personal, las credenciales, React, las dependencias y la versión distribuida quedaron fuera de la ejecución.

## Cobertura

| Escenario | Evidencia |
|---|---|
| CANCEL-FIX-01 / 08 / 09 | Prueba original `CancellationDuringSqliteCommitRollsBackUncommittedCacheChanges`: exige 204, rollback, huella y última fecha de éxito conservadas, integridad y Full posterior. Ahora también exige el par terminal. |
| CANCEL-FIX-02 | `CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission`: espera señal de reintento antes de liberar el escritor y exige 204 y estado coherente. |
| CANCEL-FIX-03 | `CancellationWithPersistentWriterRemainsRecoverableWithoutAcknowledgingSuccess`: conserva el escritor hasta observar 503 y el agotamiento acotado. Verifica caché previa, recuperación Interrupted/Interrupted y cero ejecución remota al reabrir. |
| CANCEL-FIX-04 | `CancellationTerminalCommitFailureRollsBackBothRowsBeforeRetry`: falla el commit después de preparar las dos escrituras. Un lector separado ve ambos estados aún activos. El reintento concluye Cancelled/Cancelled. |
| CANCEL-FIX-05 / 06 | Dos solicitudes simultáneas entran antes de liberar las barreras, ambas reciben 204 y queda un solo resultado. La cancelación posterior recibe 409. El caso existente de finalización exitosa preserva Succeeded. |
| CANCEL-FIX-07 | Proceso hijo detenido en el commit de la transacción terminal. La reapertura recupera Interrupted/Interrupted, verifica que se conserva la caché y que no se reactiva el worker remoto. |
| CANCEL-FIX-10 | Aserciones existentes de métricas Full, Selected, Monitored y Stale, más 7 casos de GH-DEF-01. |
| Proyección del Full posterior | `SuccessfulRunSummaryRetriesBusyWithoutRepeatingRemoteWork` inyecta BUSY en el commit del resumen, exige Succeeded/Succeeded y comprueba que solo se registraron las dos operaciones remotas esperadas. |

Las pruebas emplean barreras explícitas en el interceptor, señales de reintento y un fixture SQLite independiente. Las aserciones de caché e integridad originales permanecen. El auditor posterior abre los archivos sintéticos mediante Microsoft.Data.Sqlite ReadOnly, pooling deshabilitado. Correlaciona el directorio creado con el inicio del test en el TRX y registra integridad, FK, migraciones, duplicados, Job/Run y ausencia de trabajos activos o huérfanos.

## Campañas intermedias preservadas

- `5b71345`: focal 16/16 y prueba original 10/10. Primera relacionada 52/53. Un fixture Discovery abrió un contexto durante el cierre y recibió `ObjectDisposedException` de LoggerFactory. Se dejó constancia y se detuvo esa campaña.
- `887a055`: el ajuste de cierre pasó focal 16/16, launcher 4/4 y prueba original 10/10. Las primeras dos tandas relacionadas pasaron 53/53. La tercera se detuvo en 52/53 por el Full posterior. El fixture conservó Cancelled/Cancelled para la cancelación y mostró que la nueva admisión sí ocurrió. Tanto el Full inicial como el posterior confirmaron Run Succeeded y caché, pero sus Jobs quedaron Failed/Persistence. Otra base, de una prueba aprobada, contenía el mismo desajuste en el Full inicial. El código de SQLite de esos fallos de proyección no quedó capturado. Se añadió la prueba de inyección BUSY en el guardado de Job y se volvió a usar un candidato distinto para la campaña.

## Validación del candidato definitivo

Candidato funcional `2f21213986b8f2d4deb117a68b2eabdc079e2c80`. Incluye `5b71345` para el par de cancelación y `887a055` para el orden de cierre. La proyección de resultados se registró en el último commit. El manifiesto local `candidate-build-final.json` vincula los hashes de los binarios probados con el commit.

| Validación | Resultado |
|---|---:|
| Build Release | 0 errores, 0 advertencias |
| Focal final | 17/17 |
| Prueba original aislada | 10/10 |
| Relacionada 1 | 54/54 |
| Relacionada 2 | 54/54 |
| Relacionada 3 | 54/54 |
| Regresión completa de pruebas unitarias | 41/41 |
| Regresión completa del launcher | 4/4 |
| Regresión completa de integración | 163/163 |
| Total real de la regresión completa | 208/208 |
| EF Core | Sin cambios de modelo pendientes |

La regresión completa se ejecutó una vez después de las tres tandas aprobadas. La única exclusión fue `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`. No se ejecutó una campaña separada de benchmarks. En los TRX de la regresión no constan fallos, pruebas omitidas ni abortos. Las siete pruebas de Discovery forman parte del total. EF informó únicamente la advertencia de versión de la herramienta 10.0.9 frente al runtime 10.0.13.

La raíz de evidencias es `.artifacts/rel-02a-14d-2a/`. Contiene `Run-CancellationDurabilityValidation.ps1` para PowerShell 5.1, `focused-result-projection.trx`, `stability-20261130-190359243/`, `full-20261130-191216705/`, logs de build, validación de EF Core y las campañas históricas interrumpidas.

La auditoría independiente `independent-sqlite-audit.json` confirmó **40/40 fixtures retenidos del candidato definitivo**. En todos se pudo abrir el archivo principal en exclusividad después del cierre, `integrity_check=ok`, cero errores de claves foráneas, 19 migraciones, cero claves duplicadas y ausencia de Job/Run activos o incoherentes. Los dos fixtures históricos con diferencias Job/Run se conservaron en el mismo inventario para mantener trazabilidad. Las pruebas del proceso hijo ya verificaron integridad y relaciones por lectura SQLite antes de su limpieza.

## Dictamen

**REL-02A.14D.2A: COMPLETO.**

**REL-02A.14D.2: COMPLETO.**

**APTO PARA GENERAR CANDIDATO PORTABLE 0.1.5.**

El dictamen aplica a la preparación técnica. La certificación funcional de un nuevo paquete y las comprobaciones corporativas reales siguen su alcance separado. Una base que permanezca inaccesible tras el presupuesto de escritura conserva el trabajo pendiente hasta que DCC pueda reconciliarlo en un arranque posterior.
