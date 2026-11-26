# REL-02A.13.2 — Certificación final del motor de sincronización GitHub

**Dictamen final consolidado: COMPLETO para la certificación local simulada (REL-02A.13.2C).**
**Rama:** `feature/REL-02-integrations-certification`
**Commit inicial auditado en este informe:** `b34734f4536bf46703cdc6ad70deea9f4d050ce8`
**Commit candidato final certificado:** `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`
**Fecha:** 2026-11-25

El diagnóstico y las conclusiones que siguen reflejan intentos anteriores y se conservan como historial. El addendum REL-02A.13.2C al final actualiza el dictamen de la suite acumulada y del benchmark; no certifica GitHub real.

## Resumen

No se encontraron defectos funcionales reproducidos que justifiquen cambiar código. El build Release, React y EF Core pasan. En esta sesión pasaron pruebas aisladas del contrato durable y del proyecto Launcher. La suite completa no se certificó.

La causa observada de parte de los timeouts es una falla de comunicación entre procesos de VSTest: un testhost de UnitTests reporta `SocketException 10013` (acceso al socket denegado), y un servidor HTTP de control en `127.0.0.1` iniciado desde un PowerShell hijo no fue accesible desde el PowerShell padre (`curl (7)`). Sin embargo, otros testhosts sí se conectaron y una prueba del Launcher pasó; por tanto, la restricción es intermitente o específica de determinados procesos/escenarios y no se atribuye universalmente al entorno.

El benchmark durable se ejecutó de forma aislada. Una ejecución con `--blame-hang` se detuvo antes de la prueba por timeout del `datacollector`; otra ejecución sin blame llegó a marcar el benchmark como activo, pero no produjo resultado en más de 10 minutos. Se detuvo esa corrida propia. No hay mediciones válidas y no se puede distinguir con la evidencia disponible entre costo/bloqueo del escenario con SQLite y una limitación del runner durante esa ejecución.

## Entorno y diagnóstico VSTest

- SDK seleccionado: .NET `10.0.402`; SDKs instalados: `9.0.320`, `10.0.100-preview.5.25277.114`, `10.0.402`.
- Runtime usado por los testhosts: `.NET 10.0.15`, x64, Windows; el proyecto apunta a `net10.0`.
- `dotnet --info` imprimió datos del SDK/runtime, pero además lanzó `Win32Exception (5) Access denied` consultando Service Control Manager para información de workloads. Es un límite de consulta del entorno, no evidencia de fallo de compilación.
- Los tres proyectos usan `Microsoft.NET.Test.Sdk 17.14.1`, `xunit 2.9.3`, `xunit.runner.visualstudio 3.1.4`. No se cambiaron paquetes.
- La traza de diagnóstico avisó que el plugin opcional `Microsoft.Diagnostics.NETCore.Client` no se pudo cargar porque falta `Microsoft.Bcl.AsyncInterfaces 9.0.0.8`. La ejecución continuó a crear el testhost; no hay evidencia de que ese aviso originara el error de socket, así que no se actualizaron dependencias.
- No había variables `VSTEST_*` ni `DOTNET_*` configuradas. `TEMP`/`TMP` apuntan a la ubicación aislada de la aplicación Codex.
- La enumeración de procesos de Windows no es fiable desde esta sesión: `tasklist` devolvió error de credenciales y `Get-Process` no mostró resultados utilizables. No se finalizó ningún proceso ajeno ni DCC Personal.
- Tras interrumpir la corrida propia del benchmark se cerró el comando VSTest de esta sesión; no se pudo certificar por enumeración del SO que Windows hubiera terminado todos los procesos hijo de prueba.

### Evidencia del handshake

En `.artifacts/rel-02a-13.2/unit-min.diag.log` VSTest abre un socket en `127.0.0.1:57676`, inicia `testhost.exe` PID 22048 y espera su conexión. El host registra la conexión inicial, pero después el callback de comunicación lanza `SocketException (10013)`, “acceso a un socket no permitido por sus permisos de acceso”. El host no entrega casos al runner y VSTest vence a los 90 segundos; el TRX resulta `Failed`, con total 0, no con una aserción funcional fallida.

El servidor de control independiente alcanzó `TcpListener.Start()` en loopback y publicó su puerto; la solicitud desde otro proceso devolvió `curl (7)`, HTTP 000. El proceso control que creó la prueba terminó y no se cambió firewall, proxy o políticas.

La prueba mínima del Launcher pasó en el mismo entorno y el testhost de integración se conectó en otras ejecuciones. Por eso la evidencia confirma fallas de socket/handshake en el runner, pero no prueba que toda comunicación local esté bloqueada.

### Resultados de pruebas por proyecto

| Proyecto/escenario | Resultado en esta sesión | Evidencia |
|---|---|---|
| UnitTests — test mínimo `AlertEvaluatorTests.Inapplicable_condition_is_not_applicable` | NO EJECUTADO | VSTest encontró 1 caso, pero falló handshake de socket al testhost después de 90 s; TRX 0 casos. No es una falla de assertion. |
| IntegrationTests — admisión durable, idempotencia y reinicio de job en cola | APROBADO | `DurableJobAdmissionIsIdempotentAndRestartReconcilesQueuedScopeWithoutExecutingIt`, 1/1, 4 s, SQLite temporal. |
| IntegrationTests — proyecto completo | SIN RESULTADO | El testhost conectó inicialmente y quedó esperando; la ejecución se interrumpió por falta de progreso antes de obtener TRX terminal. |
| IntegrationTests — benchmark con blame | NO EJECUTADO | `datacollector` no conectó después de 90 s; el stack falla en `ProxyDataCollectionManager.Initialize`, antes de ejecutar el benchmark. No se aumentó el timeout. |
| IntegrationTests — benchmark sin blame | INCONCLUSO | La traza muestra descubrimiento, inicio del ensamblado y el benchmark activo; tras más de 10 min no hubo terminal ni métricas. Corrida detenida manualmente. |
| Launcher.Tests — test mínimo de diagnóstico de inicio | APROBADO | `StartupDiagnosticLogTests.Diagnostic_log_records_phase_and_exception_type_without_exception_message`, 1/1, 230 ms. |
| Suite completa solución | NO CERTIFICADA | Corridas anteriores abortaron por handshake VSTest; en esta sesión no se obtuvo una corrida completa final. |

Las pruebas focales 7/7, incluyendo cancelación selectiva y migraciones desde fixtures 14/16/17, que aparecen en REL-02A.13.1 son evidencia histórica de esa sesión; no se suman a los resultados de esta sesión ni se presentan como suite completa.

La línea base histórica de A.13 fue 167/167 (41 UnitTests, 123 IntegrationTests, 3 Launcher.Tests). El total descubierto y aprobado de la revisión actual no está disponible porque las suites finales no produjeron resúmenes completos; no se infiere ni se suma un nuevo total a partir de pruebas focales.

## Diagnóstico del benchmark end-to-end

La prueba es `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`. Usa 276 repositorios, 8 fallos simulados, concurrencias 1/2/3/5 y tres repeticiones por nivel, con una SQLite temporal distinta por repetición. El cronómetro comienza después de HTTP 202 y termina cuando el job se observa terminal. Luego consulta cada base independientemente para integridad, claves foráneas y conteos.

La traza de la ejecución limpia demuestra que el test fue descubierto e iniciado y seguía como `ActiveTest`; no hay evidencia de que la prueba terminara, de un timeout de su polling interno, de un error SQLite ni de la aserción que produciría. No se obtuvo un perfil de CPU/memoria: las herramientas de proceso están restringidas. Por ello:

- Las latencias de los cuatro niveles, medianas, mínimos y máximos: **NO DISPONIBLES**.
- Tiempo en cola/procesamiento/persistencia, solicitudes simultáneas, reintentos, consumo de memoria y conteos finales: **NO MEDIDOS en esta ejecución**.
- El resultado anterior de REL-02A.13 (medición solo de fase remota simulada) se conserva como histórico; no reemplaza este benchmark.
- No se recomienda cambiar la concurrencia predeterminada a partir de esta evidencia.

El escenario debe repetirse en PowerShell normal, primero con las pruebas individuales y luego el benchmark separado. Si vuelve a no concluirse, hacen falta el TRX, el log VSTest y datos de recursos de Windows para saber si la demora está en el código de sincronización, SQLite o el host de pruebas.

## Matriz de cancelación

| Ventana | Estado | Resultado/evidencia |
|---|---|---|
| 1. Job Queued | APROBADO | `QueuedJobCanBeCancelledBeforeWorkerReadWithoutRemoteRequests`; terminal `Cancelled`, cero solicitudes remotas. |
| 2. Adquisición de credenciales | APROBADO | `CancellationDuringCredentialReadIsPropagatedWithoutRemoteRequest`; proveedor de prueba bloqueable, cero solicitudes remotas. |
| 3. Espera del semáforo HTTP | APROBADO | Cancelación durante espera con capacidad 1; permiso global reutilizable por llamada posterior. |
| 4. Solicitud HTTP | APROBADO | Handler bloqueado observa cancelación; un intento y permiso liberado. |
| 5. Lectura del cuerpo HTTP | APROBADO | Contenido simulado bloqueado cancela; respuesta/cupo liberado para petición posterior. |
| 6. Paginación | APROBADO EN CLIENTE | Cancelar en la segunda página detiene páginas posteriores. El marcador de caché no comparte esta barrera end-to-end. |
| 7. Backoff | APROBADO | `ControlledTimeProvider`; cancelación detiene reintentos antes de otro GET. |
| 8. Espera por rate limit | APROBADO | Respuesta 429 simulada y timer virtual; no hay otro GET después de cancelar. |
| 9. Espera de persistencia | NO VERIFICADO | No hay una barrera aprobada de contención/cancelación del escritor SQLite coordinado. |
| 10. Transacción SQLite | NO VERIFICADO | Crash recovery abrupto no sustituye cancelación cooperativa. La exploración de cierre transaccional falló; sin certificación. |
| 11. Procesamiento parcial | APROBADO | Reejecutada `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache`; run cancelado y caché previa stale conservada. |
| 12. Cierre ordenado del host/launcher | NO VERIFICADO | Exploración aislada encontró errores de ciclo de vida y reinicio; no equivale a prueba del launcher de escritorio. |
| 13. Carrera cancelación/finalización | APROBADO tras corrección | Si el run ya es terminal, cancelación responde HTTP 409. La barrera valida job `Succeeded` y único estado terminal. |

La sesión REL-02A.13.2B ejecutó 10 pruebas focales: nueve nuevas y una reutilizada, 10/10 aprobadas. La prueba de carrera detectó y corrigió una aceptación tardía de cancelación. El detalle por assertion y comando está en `docs/verification/REL-02A.13.2B-github-cancellation-certification.md`. La cobertura sigue parcial hasta certificar CANCEL-09, CANCEL-10 y CANCEL-12.

No se implementaron puntos de fallo ni pruebas de proceso hijo para las ventanas A–F de cierre abrupto. Las pruebas STAB de terminación abrupta de procesos validan SQLite/host startup y no prueban esta máquina de jobs. No se declara pérdida ni recuperación certificada en esas ventanas.

## Migraciones, datos y seguridad

- EF tiene 19 migraciones; no se aplicaron migraciones a SQLite Personal ni a otra base persistente.
- A.13.1 registró 4/4 escenarios focales de backup/migración desde fixtures 14, 16 y 17. La migración actual parte de 19; el comportamiento de rechazo de base más nueva por un binario antiguo y una suite acumulada final no se certificaron nuevamente en A.13.2.
- No se ejecutó GitHub real, no se usaron credenciales y no hubo escrituras remotas.
- No se modificó el modelo, paquetes, código funcional ni credenciales.
- Los logs de diagnóstico y TRX son datos locales ignorados bajo `.artifacts/rel-02a-13.2` y `tests/*/TestResults`; no se agregan al repositorio. El escaneo anterior encontró solo el canario sintético de redacción dentro del mock.

## Validaciones finales

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: APROBADO, 0 advertencias, 0 errores.
- `dotnet test`: PARCIAL; casos focales listados arriba, sin suite completa final.
- `npm run build`: APROBADO.
- `npm run lint`: APROBADO, sin diagnósticos.
- `dotnet ef migrations has-pending-model-changes --no-build --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --configuration Release`: APROBADO, no hay cambios de modelo pendientes. La herramienta 10.0.9 es anterior al runtime 10.0.13.
- React Doctor: PENDIENTE por `ENOTFOUND registry.npmjs.org` en el intento anterior; no se cambiaron dependencias.
- `git diff --check`: se ejecutará de nuevo al cerrar esta documentación.

## Comandos para sesión normal de PowerShell

Ejecutar desde una consola Windows normal, sin elevación, con DCC cerrado para evitar interferencia. Las pruebas usan sus SQLite temporales; no se debe configurar `Database:PersonalPath` ni usar `personal.db`.

```powershell
Set-Location C:\Desarrollo\DeveloperControlCenter
New-Item -ItemType Directory -Force .artifacts\rel-02a-13.2 | Out-Null

dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1
if ($LASTEXITCODE -ne 0) { throw 'Build Release falló' }

dotnet --info
dotnet --list-sdks
dotnet --list-runtimes

dotnet test .\tests\DeveloperControlCenter.UnitTests\DeveloperControlCenter.UnitTests.csproj -c Release --no-build --no-restore --diag:.artifacts\rel-02a-13.2\unit.diag.log --logger "trx;LogFileName=unit.trx"
if ($LASTEXITCODE -ne 0) { throw 'UnitTests falló' }

dotnet test .\tests\DeveloperControlCenter.IntegrationTests\DeveloperControlCenter.IntegrationTests.csproj -c Release --no-build --no-restore --diag:.artifacts\rel-02a-13.2\integration.diag.log --logger "trx;LogFileName=integration.trx"
if ($LASTEXITCODE -ne 0) { throw 'IntegrationTests falló' }

dotnet test .\tests\DeveloperControlCenter.Launcher.Tests\DeveloperControlCenter.Launcher.Tests.csproj -c Release --no-build --no-restore --diag:.artifacts\rel-02a-13.2\launcher.diag.log --logger "trx;LogFileName=launcher.trx"
if ($LASTEXITCODE -ne 0) { throw 'Launcher.Tests falló' }

dotnet test .\tests\DeveloperControlCenter.IntegrationTests\DeveloperControlCenter.IntegrationTests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency" --logger "trx;LogFileName=benchmark.trx"
if ($LASTEXITCODE -ne 0) { throw 'Benchmark durable falló o no terminó' }

dotnet test DeveloperControlCenter.sln -c Release --no-build --no-restore -m:1 --logger "trx;LogFileName=REL-02A-13.2-full.trx"
if ($LASTEXITCODE -ne 0) { throw 'Suite completa falló' }
```

Conservar el resumen de cada comando, los conteos TRX y, si falla el handshake, los mensajes de `testhost`/`datacollector`. No publicar logs completos sin revisarlos, porque incluyen rutas locales. Si solo la ejecución Codex vuelve a fallar y PowerShell normal pasa, compartir la evidencia resumida y clasificar el runner de Codex como restricción.

## Evidencia manual normal de Windows — 2026-11-25

Se revisaron los TRX y diagnósticos existentes, generados desde PowerShell normal de Windows. No se repitió la suite ya terminada. Los cuatro TRX son `Completed`, sin resultados distintos de `Passed`, sin fallidas, abortadas ni omitidas:

| Archivo local | Total | Aprobadas | Fallidas | Aborted | NotExecuted | Duración reportada |
|---|---:|---:|---:|---:|---:|---|
| `unit-manual.trx` | 41 | 41 | 0 | 0 | 0 | 4.4 s según ejecución manual |
| `launcher-manual.trx` | 3 | 3 | 0 | 0 | 0 | 1.7 s según ejecución manual |
| `integration-manual.trx` | 125 | 125 | 0 | 0 | 0 | 194.6 s según ejecución manual; excluyó el benchmark durable |
| `benchmark-manual.trx` | 1 | 1 | 0 | 0 | 0 | 633.5279372 s para el caso individual; VSTest informó 639 s |

Total: **170/170 aprobadas**, 0 fallidas, 0 abortadas y 0 omitidas. El usuario reportó código de salida 0 para cada comando y diagnósticos con `IsAborted=False`, `IsCanceled=False`. Los logs y TRX se conservaron solo localmente y no se agregan a Git. Los errores de handshake observados dentro de Codex no se reprodujeron en estas corridas manuales.

### Benchmark durable

La prueba `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency` completa 12 ejecuciones (tres por cada nivel). Cada ejecución verificó HTTP 202 y estado terminal `PartialSuccess`; 276 repositorios descubiertos, 268 exitosos, 8 fallidos, 804 elementos, 277 requests simulados y los contadores del job. Sobre cada SQLite independiente en modo de solo lectura verificó `integrity_check=ok`, `foreign_key_check` vacío, 276 filas de repositorio, 804 items, un run con contadores esperados y un job terminal con contadores esperados. El benchmark conserva working set máximo del proceso; verificó el máximo de **concurrencia de lectura de repositorios**, no concurrencia HTTP.

| Concurrencia de repositorios | Repeticiones ms | Mediana | Mín–máx | Pico working set |
|---:|---|---:|---:|---:|
| 1 | 51319, 51750, 56839 | 51750 | 51319–56839 | 231333888 bytes |
| 2 | 50449, 54636, 56833 | 54636 | 50449–56833 | 248258560 bytes |
| 3 | 44944, 48139, 53275 | 48139 | 44944–53275 | 263208960 bytes |
| 5 | 44509, 50265, 51685 | 50265 | 44509–51685 | 270327808 bytes |

Las 12 repeticiones reportaron 277 solicitudes HTTP simuladas, ocho fallos intencionales y persistencia de 276 repositorios/804 elementos. Suma: 3312 procesamientos de repositorio y 3324 requests. La concurrencia 3 obtuvo la mediana menor, 6.98% por debajo de concurrencia 1. La concurrencia predeterminada permanece 3 (rango 1–5). El TRX individual reportó 633.5279372 s; VSTest 639 s; cronómetro externo PowerShell 18 min 27.427 s. Son relojes distintos y no se atribuye la diferencia al motor.

No se midieron concurrencia HTTP máxima en el benchmark, tasa/reintentos por repositorio, cola frente a procesamiento, tiempos separados de red y persistencia, crecimiento del archivo SQLite, cantidad máxima de entidades en memoria ni p50/p95. No extrapolar estos datos sintéticos a GitHub real.

### Cobertura confirmada en la ejecución acumulada

El TRX de 125 integraciones incluye y aprobó escenarios de: migración de copia consistente desde fixtures 14/16/17; backup con transacciones WAL; rechazo de esquema más nuevo sin modificar el original; backup/migración fallidos; integridad/FK; y seis puntos de terminación abrupta del **host durante la migración SQLite**. También incluye cobertura de canarios de secretos, cliente de solo lectura, estados HTTP, rate limits acotados, estado stale y retención de caché ante fallas/cancelación selectiva. Esto consolida pruebas automatizadas locales sobre bases temporales; no equivale a pruebas de caída del worker GitHub durante una sincronización.

### Pendientes obligatorios de worker GitHub

La revisión de `GitHubSyncJobQueue` y de los casos incluidos en el TRX no encontró harness de proceso hijo ni inyectores controlados para los puntos solicitados. Los escenarios existentes `DurableJobAdmissionIsIdempotentAndRestartReconcilesQueuedScopeWithoutExecutingIt`, `RestartMarksRunningRecoveryInterruptedAndKeepsAffectedCacheStale` y `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` son pruebas de host/reconciliación con estados persistidos o cancelación cooperativa; no demuestran terminación abrupta del proceso en ventanas A–F. No se añadió código ni pruebas para esas ventanas en esta certificación.

| Ventana abrupta de job | Estado | Evidencia/límite |
|---|---|---|
| A. Persistido antes de enqueue | NO VERIFICADO | Reconciliación de Queued sintético sí pasa; no hay kill real entre SaveChanges y escritura al canal. |
| B. Canal encolado antes de iniciar worker | NO VERIFICADO | No hay barrera de proceso hijo en ese límite. |
| C. Running antes de completar repositorio | NO VERIFICADO | Reinicio con un run sintético Running no mata worker real en ese punto. |
| D. Terminación durante transacción SQLite | NO VERIFICADO para worker | WAL/backup/migraciones y rollback están probados; no existe inyección de terminación dentro de transacción de sync. |
| E. Resultados persistidos antes de estado terminal | NO VERIFICADO | No se interrumpe el proceso entre persistir resultados y guardar terminalidad del job. |
| F. Terminación durante cancelación pendiente | NO VERIFICADO | Cancelación selectiva aprobada es cooperativa, no kill abrupto. |

Matriz de cancelación (requisito de 13 ventanas): Queued explícito, credenciales, espera de semáforo HTTP, solicitud, lectura de cuerpo, paginación, backoff, rate-limit, espera de persistencia, transacción SQLite, procesamiento parcial, cierre ordenado durante sync y carrera cancelación/finalización: **NO CERTIFICADO de extremo a extremo**. La prueba de cancelación selectiva demuestra retención de caché stale en un escenario; las pruebas del cliente de HTTP muestran que se pasa CancellationToken a send/read y semáforos, pero no sustituyen una cancelación determinista en cada barrera. No se afirma una regresión funcional.

### Validación acumulada y límites

Según los resultados manuales entregados, build Release (8 proyectos), las 170 pruebas anteriores, React build/lint y el model check de EF Core finalizaron correctamente; no hubo cambios de código ni migraciones en esta actualización documental. `git diff --check` se ejecuta al registrar este addendum. La evidencia de `has-pending-model-changes` permanece correspondiente a la corrida documentada; no se volvió a ejecutar EF. React Doctor sigue pendiente por DNS y es auxiliar no bloqueante.

**Dictamen previo a REL-02A.13.2C: PARCIAL.** Está aprobada la suite manual acumulada y el benchmark durable sintético, además de la cobertura de migraciones/seguridad indicada. No se satisfacía el criterio de cierre porque los seis crashes del worker y las 13 ventanas de cancelación no se habían ejecutado en la regresión acumulada. Este estado fue superado por el addendum final REL-02A.13.2C. No usar SQLite Personal, GitHub real ni credenciales.

## Addendum REL-02A.13.2A — recuperación abrupta del worker

Se implementó un harness Testing-only con proceso hijo, fakes y SQLite aislada. El hook no se registra ni se resuelve en Production; solo Testing registra un no-op por defecto que el test factory sustituye. La prueba focal `WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry` terminó abruptamente el hijo en seis puntos deterministas y obtuvo **6/6 aprobadas** en Windows. CRASH-04 verificó una transacción SQLite abierta mediante `DbCommand.Transaction != null` antes de terminar el proceso. Los seis reinicios fueron recuperables, con integridad `ok`, FK vacías, sin jobs activos huérfanos ni ejecución remota posterior; la matriz por escenario y el comando están en `docs/verification/REL-02A.13.2A-github-worker-crash-recovery.md`.

Build Release de la solución: aprobado con cero warnings/errors. La regresión acumulada excluyendo el benchmark durable volvió a topar con el timeout de 90 s de handshake testhost en UnitTests, IntegrationTests y Launcher.Tests; los TRX de esa corrida tienen total cero y no se cuentan como ejecución. El benchmark no se repitió. Las seis ventanas CRASH quedan aprobadas, pero la suite acumulada sigue no verificada y la matriz de cancelación de 13 ventanas no se ejecutó en A.13.2A. Dictamen global de certificación continúa **PARCIAL**.

## Addendum REL-02A.13.2B — cancelación y cierre de worker

Este addendum actualiza únicamente la cobertura de cancelación; no cambia el estado de la suite acumulada, los seis escenarios CRASH ni el benchmark. El filtro focal de cancelación se ejecutó en IntegrationTests: 14/14 aprobadas. La prueba `RuntimeExitStopsActiveGitHubWorkerReleasesDatabaseLockAndRestartsWithoutResume` ejecutó el runtime real del launcher, con Kestrel loopback y SQLite Testing temporal: 1/1 aprobada. GitHub y Credential Manager fueron sustituidos por fakes.

Quedaron aprobadas las ventanas CANCEL-09, CANCEL-10 y CANCEL-12. CANCEL-09 usó una transacción externa `BEGIN IMMEDIATE` para reservar el escritor nativo SQLite; el código no contiene un semáforo adicional de escritura, por lo que no se afirma que exista uno. Cancelar preservó la caché confirmada y la fecha de último éxito; se pudo ejecutar otra sync y la base pasó integridad/FK. CANCEL-10 abrió una transacción EF real, pausó antes de commit y solicitó cancelación; el cambio de caché no confirmado se revirtió, no se guardó el item sintético, la caché previa permaneció igual y una escritura posterior funcionó. CANCEL-12 invocó `LauncherRuntime.StopAsync`, que también usa el bloque `finally` del launcher; el worker activo terminó controladamente, el lock se liberó, reiniciar la misma SQLite recuperó un job terminal sin reanudar la operación remota y la base pasó integridad/FK. No fue una inspección visual de la bandeja.

La regresión focal completa de cancelación pasó 15/15 en 33 s; la integración del runtime pasó 1/1 en 10 s. Las pruebas dejaron archivos SQLite puramente sintéticos bajo `%TEMP%`; VSTest mantiene handles nativos hasta el teardown, por eso esos directorios aislados se conservan y no se borraron a la fuerza. No contienen datos de Personal ni credenciales persistidas.

El worker ahora señaliza cancelación antes de persistir `CancelRequested`, de modo que una escritura SQLite bloqueada puede observar la cancelación. El servicio limpia el change tracker y recarga el run durable antes de guardar el estado terminal; cualquier transacción EF aún expuesta se revierte sin token cancelable. El apagado marca la cola como no disponible y rechaza nuevos enqueues antes de persistirlos. Los hooks y callbacks para configurar el host solo están disponibles en Testing (los overrides de configuración se restringen a Development/Testing).

El build Release y `git diff --check` del cierre se registran en el informe específico `REL-02A.13.2B-github-cancellation-certification.md`. La suite completa y benchmark continúan diferidos a REL-02A.13.2C. Dictamen de esta actividad: **COMPLETO para CANCEL-01 a CANCEL-13**; no implica certificación de GitHub real, UI visual ni suite acumulada.

### Addendum REL-02A.13.2C — cierre de regresión acumulada

En el commit candidato `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`, la ejecución de PowerShell normal aprobó build Release (0 warnings/errores), UnitTests 41/41, Launcher.Tests 4/4, IntegrationTests 143/143 excluyendo únicamente el benchmark durable, y benchmark separado 1/1. La suite acumulada contiene CRASH-01..06, CANCEL-01..13 y pruebas de migraciones/WAL/recuperación. No se sumaron ejecuciones históricas. Los TRX y tiempos se documentan en `docs/verification/REL-02A.13.2C-github-final-regression.md`.

El benchmark completó 276 repositorios simulados/8 fallos, 3 repeticiones en concurrencias 1/2/3/5; cada repetición hizo 277 requests y persistió 276 repositorios/804 items con integridad SQLite y FK válidas. Las medianas actuales superan a las históricas en 20,4–56,8 %. La tarea no define SLO de latencia; no se atribuye causa ni se marca fallo funcional únicamente por la variación temporal. Se conserva concurrencia predeterminada 3 y se registra el aumento como señal de rendimiento a seguir.

El model check no encontró cambios pendientes; el conteo fuente de migraciones es 19. `npm run build`, `npm run lint` y la auditoría NuGet finalizaron correctamente. React Doctor y `npm audit` no pudieron acceder a `registry.npmjs.org` por `ENOTFOUND`; React Doctor queda auxiliar pendiente. No se usaron GitHub real, credenciales ni SQLite Personal. `main` y `develop` permanecen intactas.

El escaneo de patrones solo encontró el literal de una cabecera PEM en el informe histórico de distribución (sin material de clave) y el canario sintético de redacción dentro del fake de GitHub en pruebas. No hay tokens o claves reales en la evidencia añadida.

**Dictamen final REL-02A.13.2C: COMPLETO para el motor bajo GitHub simulado y SQLite temporal.** La certificación real de GitHub y la revisión visual reservada para REL-02A.14B permanecen fuera de este dictamen.
