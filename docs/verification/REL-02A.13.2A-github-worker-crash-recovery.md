# REL-02A.13.2A — GitHub worker crash recovery

**Dictamen: PARCIAL**  
**Rama:** `feature/REL-02-integrations-certification`  
**Base revisada:** `2f6d673e742d15e0d07ee82bd1bb7abf5e532578`  
**Fecha:** 2026-11-25

## Implementación de prueba

Se agregó `IGitHubSyncJobTestHook` como una barrera interna de sincronización en Application. La composición API registra un no-op solo para el ambiente `Testing`; Production no registra ni resuelve el hook y el servicio no invoca barreras. El host `Testing` permite añadir interceptores EF desde el test factory. El cliente de pruebas reemplaza el hook por una barrera con archivo de señal local y espera indefinida hasta que el proceso padre termine el árbol que él mismo inició. Todas las pruebas utilizan un directorio temporal único y SQLite exclusiva; el remoto y Credential Manager son fakes, no se utiliza GitHub real, secretos reales o SQLite Personal.

El proceso hijo es un `dotnet test` filtrado únicamente a `WorkerCrashChildScenario`; al observar la señal, el test padre ejecuta `Kill(entireProcessTree: true)` solo sobre ese proceso creado por la prueba y espera su salida. El padre reinicia `WebApplicationFactory` sobre la misma base temporal. Se verifica la condición de barrera antes de terminar el hijo; CRASH-04 solo señaliza cuando `DbCommand.Transaction` no es nulo durante una escritura a `GitHubItems`.

## Resultados CRASH-01 a CRASH-06

Ejecución focal final: `WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry`; TRX `crash-worker-focused-final.trx`, **6/6 aprobadas**, 0 fallidas/abortadas/omitidas. Se ejecutó después del build Release final.

| Caso | Barrera alcanzada antes del kill | Resultado verificado tras reiniciar |
|---|---|---|
| CRASH-01 Persistido antes de enqueue | `SaveChanges` del job terminó; hook pausó antes de crear/escribir al canal. | Job se reconcilió a `Interrupted`; no se ejecutó remoto; sin job activo/huérfano. |
| CRASH-02 Queued antes de iniciar worker | Worker queda detenido antes de leer el canal; petición recibió aceptación y el job estaba persistido/encolado. | Job se reconcilió a `Interrupted`; sin reanudación automática. |
| CRASH-03 Running durante repositorio | Remoto falso entregó items; hook pausó antes de escribirlos al canal de persistencia. | Job `Interrupted`; huella de contenido de caché y fecha de éxito global conservadas; cero requests después del reinicio. |
| CRASH-04 Transacción SQLite abierta | Interceptor observó escritura a `GitHubItems` con transacción EF/SQLite no nula y pausó el comando sin ejecutarlo. | Kill abrupto real; reinicio exitoso, `integrity_check=ok`, FK vacío; contenido previo y fecha de éxito preservados; no se observaron escrituras parciales. |
| CRASH-05 Resultados persistidos antes del job terminal | Servicio completó la sincronización (run e items confirmados); hook pausó antes de guardar estado terminal del job. | Recovery correlacionó el run y marcó job `Succeeded`; tres items, sin duplicados, contenido conservado. No hizo otra llamada remota. |
| CRASH-06 Cancelación pendiente | Estado `CancelRequested` se confirmó en SQLite; hook pausó antes de cancelar cooperativamente el token. | Reinicio reconcilió a `Interrupted`; caché previa conservada y fecha global de éxito sin avance; no hubo retry automático. |

En los seis casos se comprobaron salida no normal del proceso hijo posterior a la terminación solicitada, recuperación HTTP del host, identidad del job, cero jobs en estados Queued/Running/CancelRequested, ausencia de jobs sin instalación, `PRAGMA integrity_check=ok` y `PRAGMA foreign_key_check` sin filas. Para CRASH-03/04/06 se comparó huella de campos de contenido y fecha de último éxito; el marcador stale puede cambiar legítimamente al reconciliar interrupción. Para CRASH-05 se comprobó persistencia sin duplicación después de finalizar el run.

## Validaciones

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: **APROBADO**, 0 advertencias, 0 errores.
- Pruebas nuevas focales CRASH-01..06: **APROBADO**, TRX 6/6.
- Regresión acumulada de la solución excluyendo el benchmark durable: **NO VERIFICADA por runner**. `vstest.console` agotó 90 s esperando conexión del testhost en UnitTests, IntegrationTests y Launcher.Tests. Los tres TRX de esa corrida tienen total 0; no son fallos de assertions ni se consideran pruebas aprobadas. No se aumentó `VSTEST_CONNECTION_TIMEOUT`.
- Benchmark durable: no se repitió. Se conserva la medición anterior de A.13.2.
- `git diff --check`: ejecutar antes del commit.

### Comandos de reproducción en PowerShell normal

Desde `C:\Desarrollo\DeveloperControlCenter`, con DCC cerrado y sin definir `Database:PersonalPath`:

```powershell
dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1
if ($LASTEXITCODE -ne 0) { throw 'Build Release falló' }

dotnet test .\tests\DeveloperControlCenter.IntegrationTests\DeveloperControlCenter.IntegrationTests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry" --logger "trx;LogFileName=crash-worker-focused.trx"
if ($LASTEXITCODE -ne 0) { throw 'CRASH-01..06 falló' }

dotnet test DeveloperControlCenter.sln -c Release --no-build --no-restore -m:1 --filter "FullyQualifiedName!~Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency" --logger "trx;LogFileName=rel-02a-13.2a-regression.trx"
if ($LASTEXITCODE -ne 0) { throw 'Regresión acumulada falló o VSTest no concluyó' }
```

## Limitaciones

- La regresión acumulada completa no quedó certificada en este runner por fallos de handshake VSTest, aunque sí terminó el build y los seis escenarios focales.
- El benchmark no se repitió por instrucción.
- No se ejecutó la matriz de cancelación de 13 ventanas; corresponde a REL-02A.13.2B y permanece fuera de esta tarea.
- La prueba no involucra GitHub real, credenciales, repositorios externos ni la base Personal.

**Conclusión:** los seis puntos de terminación abrupta se implementaron como pruebas de proceso hijo y pasaron individualmente en Windows. La certificación acumulada permanece **PARCIAL** hasta ejecutar la suite excluyendo el benchmark en una sesión normal de PowerShell que permita el handshake de VSTest.
