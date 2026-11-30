# REL-02A.14D.1 — Diagnóstico y cierre de pendientes GitHub corporativo

Fecha: 2026-11-30, America/Mexico_City. Base: `60c2a880776156956fc83f4fd60bacff0496cd27`, en `feature/REL-02-integrations-certification`. Instalación Personal 0.1.4.

**Dictamen: PARCIAL.** El diagnóstico de GH-DEF-01 y las verificaciones locales GH-VAL-01/02 están completos. La certificación corporativa sigue pendiente de revisión de la corrección, de la evidencia de permisos efectivos y de una decisión sobre la ausencia de Commit Status naturales en el conjunto autorizado.

## GH-DEF-01 — causa y alcance

1. `GitHubRemoteClient.cs`: `GetAllAsync` sigue el encabezado Link. `SendWithRetryAsync` emite un diagnóstico por intento instrumentado de datos, incluidos reintentos, fallos HTTP y fallos de transporte. `GetInstallationTokenAsync` emite `CreateInstallationToken` para el POST de autenticación instrumentado. Reutilizar un token vigente no genera POST. Un error local, como una credencial ausente antes de enviar, no cuenta como solicitud.
2. `GitHubApplicationService.cs`, `SynchronizeCoreAsync`: `Record` incrementa el total en memoria y el acumulador de operación. `FlushAll` agrega las filas `GitHubSyncOperationResult` a EF, pero no asigna `GitHubSyncRun.HttpRequestCount`. Discovery termina y guarda antes de la única asignación, que está dentro del procesamiento por repositorio. `CompleteRun` solo actualiza el reloj y la fecha de progreso. Por ello se guardan detalles con solicitudes y un resumen en cero.
3. El alcance por código es mayor que Discovery. El fallo inicial de autenticación o catálogo usa la misma finalización sin copiar el contador en cualquier modo. También son susceptibles ejecuciones que consultan catálogo pero no llegan a procesar un repositorio, por ejemplo Full con catálogo vacío o un alcance cuyos repositorios no están disponibles. En las rutas con repositorios procesados se guarda un valor de progreso y el final depende de ese último valor. Cancelación y otros fallos tienen rutas de persistencia separadas que pueden retener el último total confirmado. El cero de una selección vacía que termina antes de llamar a GitHub es válido. La reproducción focal de esta fase confirma Discovery; los demás alcances se identificaron por inspección.
4. `GitHubSyncJobQueue.cs` copia el contador persistido en la finalización y al construir la vista de progreso. `DatabaseMigrationHostedService.cs` lo copia al reconciliar jobs. `GetSyncRunsAsync` y `GetSyncRunAsync` lo proyectan mediante `RunView`, y `GetSyncDiagnosticsSummaryAsync` suma los runs. `GitHubEndpoints.cs` expone esas vistas de historial y el detalle conserva `RequestCount` y `RetryCount` por operación. `GitHubContracts.cs` y `features/github/api.ts` ya contienen ambos campos. `GitHubPage.tsx` muestra el valor recibido en progreso, sin calcularlo. El esquema SQLite ya tiene las columnas del run, job y operación.

### Reproducción automatizada

Cuatro casos pasaron en Windows con `WebApplicationFactory`, SQLite temporal y el cliente real de DCC sobre un `HttpMessageHandler` simulado. Se ejercitó el endpoint durable Discovery y se comprobó el historial persistido y sus operaciones. El catálogo exitoso respondió en páginas de 100, 100 y 78. El TRX registra 4/4, cero fallos u omitidas. El primer intento de compilación en el entorno aislado quedó sin salida y se canceló. La ejecución focal posterior en Windows terminó en 16 s y emitió un aviso del analizador xUnit sobre la forma de un `Assert.Single` del arnés.

| Caso | GET catálogo | POST autenticación | Reintentos incluidos en GET | Total según detalle | Run persistido |
|---|---:|---:|---:|---:|---:|
| Tres páginas, token nuevo | 3 | 1 | 0 | 4 | 0 |
| Tres páginas, token cacheado por Test Access | 3 | 0 | 0 | 3 | 0 |
| HTTP 503 en página 2, luego éxito | 4 | 1 | 1 | 5 | 0 |
| HTTP 403 definitivo en página 2 | 2 | 1 | 0 | 3 | 0 |

El contrato observado cuenta intentos instrumentados de todas las operaciones del run, incluso fallos HTTP y reintentos. `RetryCount` es un subconjunto, no se añade nuevamente. Un fallo de transporte instrumentado puede contar sin respuesta HTTP. Un detalle sintético de error local sin intento tiene cero. En Discovery real de 14D se observaron tres GET y ningún POST contabilizado en ese run.

### Corrección mínima propuesta

Actualizar en backend el total observado antes de guardar la finalización junto con las operaciones en las rutas de éxito y error remoto inicial. Centralizar la copia del contador en el cierre normal para cubrir Discovery y ejecuciones sin repositorios procesados. Mantener el contador de progreso existente. Para cancelación, persistencia fallida o error interno, preservar la frontera de auditoría confirmada y revisar aparte si se pueden persistir los intentos restantes y sus detalles juntos, sin reinstalar entidades revertidas ni falsear un total completo. El cierre abrupto conserva únicamente los datos confirmados antes de la interrupción.

La corrección es de lógica backend y usa columnas existentes. No requiere React, cambios de esquema ni migración. Los ceros históricos se conservarían con su evidencia de detalle. Antes de distribuir, añadir aserciones de igualdad de total y detalle para los cuatro casos anteriores, token fallido, credencial ausente, catálogo vacío, objetivos no disponibles, modos Full/Monitored/Selected/Stale/Project con actividad, job e historial tras reinicio, y preservación de lo confirmado durante cancelación. Para entregar el arreglo en Personal se recomienda un candidato **0.1.5** tras revisión y regresión focal. 0.1.4 mantiene el defecto de diagnóstico, con Discovery funcional observado.

## GH-VAL-01 y GH-VAL-02 — aprobados en Windows

El procedimiento se ejecutó el 30 de noviembre a las 11:32, hora de Ciudad de México, desde PowerShell Windows 5.1 con el perfil Personal normal. La ruta efectiva correspondió al archivo existente bajo `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`. Se comprobaron ausencia de overrides incompatibles, ausencia de procesos DCC y de listeners 5191 antes y después. Se calculó el nombre de lock con `SqliteDatabaseLock.GetLockFilePath` y se abrió únicamente el archivo existente con exclusividad, sin truncarlo. La conexión se cerró y el handle se liberó al salir el helper.

Microsoft.Data.Sqlite abrió en `ReadOnly`, pooling deshabilitado y `query_only`. Resultados: `integrity_check=ok`, FK 0, 19 migraciones, 279 repositorios, 5,413 elementos, 0 duplicados de repositorios o items, 0 repositorios stale disponibles, 0 asociaciones locales, 0 jobs activos y 0 runs en curso. Los cinco monitorizados coinciden exactamente con las huellas de la selección autorizada. Persistieron cinco runs y cinco jobs terminales exitosos: un Discovery, una recuperación stale y tres Monitored. WAL y SHM estaban ausentes. Los conteos de caché incluyen ambas instalaciones.

| Categoría | Elementos |
|---|---:|
| Branch | 900 |
| Commit | 2178 |
| PullRequest | 547 |
| Review | 23 |
| CommitStatus | 28 |
| CheckRun | 847 |
| WorkflowRun | 890 |

Para repetir con DCC cerrado, ejecutar desde una consola Windows normal de la misma cuenta:

```powershell
powershell.exe -NoProfile -NonInteractive -File "C:\Desarrollo\DeveloperControlCenter\.artifacts\rel-02a-14d-1\Verify-PersonalFinalState.ps1"
```

El script usa el helper local ya compilado con las dependencias existentes de DCC y las huellas de selección de 14D. Genera un JSON con conteos y hashes, sin nombres de repositorios, credenciales ni valores de registros. Se detiene si la ruta o la exclusividad no se validan. Dos intentos preliminares fallaron en la serialización del historial por el formato de modo del job. El helper final distingue el nombre de job legado del enum de run. Las consultas permanecieron en solo lectura.

## GH-VAL-03 — permisos efectivos pendientes

La referencia declarada por el proyecto está en `docs/architecture/github-integration.md`. La evidencia histórica acredita estas lecturas en el alcance autorizado. La configuración declarada por la App corporativa y los valores efectivos del token no quedaron observados. El cliente de 0.1.4 procesa `token` y `expires_at` en la emisión, y el API local no expone permisos efectivos. Para verificarlos se necesita evidencia redactada de un administrador por un mecanismo autorizado o autorización específica para una consulta adicional que muestre solo las seis categorías. Esta fase reutilizó evidencia previa y no abrió una sesión remota adicional.

| Permiso requerido en modo read | Acceso funcional observado | Efectivo exacto |
|---|---|---|
| Metadata | Catálogo privado autorizado paginado | No verificable con la evidencia disponible |
| Contents | Ramas y commits con datos | No verificable |
| Pull requests | PR y reviews con datos | No verificable |
| Checks | Check Runs con datos | No verificable |
| Commit statuses | 26 GET HTTP 200 por sincronización controlada, sin entradas | No verificable |
| Actions | Workflow Runs con datos | No verificable |

## GH-VAL-04 — Commit Status sin datos en el alcance

La caché histórica contiene 28 filas de Commit Status fuera de la unión de los cinco monitorizados y ocho repositorios de recuperación autorizados. El conjunto autorizado tiene cero. Los GET de 14D obtuvieron HTTP 200 y los casos automatizados históricos cubren procesamiento de estados sintéticos. Check Runs y Workflow Runs constituyen categorías independientes y sí tuvieron datos reales en la muestra. Puede aceptarse expresamente la limitación residual de no observar Commit Status reales dentro del alcance autorizado, sin generar actividad remota.

## Rendimiento consolidado de 14D

| Ejecución | Duración | Solicitudes verificadas | Reintentos observados |
|---|---:|---:|---:|
| Discovery, 278 repositorios | 5.274 s | 3 GET catálogo del detalle | 0 |
| Recuperación, 8/8 | 12.756 s | 35 | 0 |
| Monitored controlada 1, 5/5 | 26.804 s | 86 | 0 |
| Monitored controlada 2, 5/5 | 23.307 s | 86 | 0 |
| Monitored adicional, 5/5 | 22.871 s | 86 del historial | Sin diagnóstico focal revisado |

Concurrencia máxima observada 3 en ambas corridas controladas. Rate limit core 12,500 en las operaciones medidas. Discovery registró 12,495 restantes, recuperación 12,460–12,492 y la segunda Monitored 12,202–12,285. La memoria pico y el tiempo aislado de escritura SQLite no quedaron medidos. Los tiempos selectivos no son comparables con la sincronización histórica de 26–29 min para 275–276 repositorios.

Evidencia local excluida de Git: `.artifacts/rel-02a-14d-1/discovery-counter.trx`, `DiscoveryCounterDiagnosticTests.cs`, `Verify-PersonalFinalState.ps1` y `personal-final-20261130-173221814.json`. La regresión 196/196 sigue siendo histórica. No se modificó código funcional ni se ejecutaron sincronizaciones en esta fase.
