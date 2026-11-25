# REL-02A.13.2 — Certificación final del motor de sincronización GitHub

**Dictamen: PARCIAL**
**Rama:** `feature/REL-02-integrations-certification`
**Commit funcional auditado:** `b34734f4536bf46703cdc6ad70deea9f4d050ce8`
**Fecha:** 2026-11-25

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
| 1. Trabajo Queued antes de iniciar | NO VERIFICADO en A.13.2 | Se probó recuperación de un Queued sintético anteriormente, pero no la cancelación explícita de una cola en esta sesión. |
| 2. Adquisición de credenciales | NO VERIFICADO | No hay prueba de cancelación en ese punto. |
| 3. Espera del semáforo HTTP | NO VERIFICADO | No hay prueba de cancelación en esa barrera. |
| 4. Solicitud HTTP | NO VERIFICADO | No hay prueba de cancelación en esa barrera. |
| 5. Lectura del cuerpo HTTP | NO VERIFICADO | El límite HTTP se ha probado, pero no esta ventana de cancelación. |
| 6. Paginación | NO VERIFICADO | No hay prueba de cancelación durante paginación. |
| 7. Backoff | NO VERIFICADO | No hay prueba determinista de cancelación durante backoff. |
| 8. Espera por rate limit | NO VERIFICADO | Falta cancelar una espera larga simulada. |
| 9. Espera de persistencia | NO VERIFICADO | No hay barrera de sincronización de prueba ejecutada en esta ventana. |
| 10. Transacción SQLite | NO VERIFICADO | La matriz de cancelación no puede sustituirse por pruebas de migración/backup. |
| 11. Procesamiento parcial | EVIDENCIA HISTÓRICA | En A.13.1 pasó `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` 1/1; no se repitió en A.13.2. |
| 12. Cierre ordenado del launcher | NO VERIFICADO para el worker | La prueba mínima del launcher pasó; no cancela una sincronización durante shutdown. |
| 13. Carrera cancelación/finalización | NO VERIFICADO | No hay prueba determinista de la carrera. |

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

## Dictamen final

REL-02A.13.2 permanece **PARCIAL**. No hay evidencia para declarar fallida una aserción funcional concreta ni para certificar la suite, cierres abruptos, matriz de cancelación o benchmark. La causa confirmada en una ejecución UnitTests es denegación Winsock 10013; el benchmark separado sí empezó, pero no finalizó dentro de más de diez minutos. Esperar resultados de los comandos de PowerShell antes de emitir una certificación completa.
