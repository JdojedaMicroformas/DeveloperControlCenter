# REL-02A.13.2C — Regresión acumulada y cierre del motor GitHub

**Dictamen: COMPLETO para el alcance local simulado.**

**Rama:** `feature/REL-02-integrations-certification`
**Commit funcional evaluado:** `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`
**Ejecución:** PowerShell normal de Windows, 2026-11-25 20:35 local
**Evidencia local:** `.artifacts/rel-02a-13.2c/evidence/20261125-203557-cbe594175b684ce2ad03812f7866315d`

## Alcance y protección

Las pruebas emplearon GitHub simulado y SQLite temporal exclusiva. No se usaron credenciales reales, GitHub real ni SQLite Personal; no se inició DCC Personal. El harness de benchmark crea una base temporal independiente por repetición, consulta la base al terminar y valida integridad, claves foráneas, conteos y estados durables. No se modificó código funcional, `main` ni `develop`; el script verificó al final la rama, el commit y la limpieza de Git.

## Build y suite acumulada

| Proyecto/ejecución | Descubiertas | Ejecutadas | Aprobadas | Fallidas | Omitidas/abortadas | Duración del comando | Resultado |
|---|---:|---:|---:|---:|---:|---:|---|
| Build Release de solución | — | — | — | — | — | 12,879 s | Aprobado; 0 warnings, 0 errores |
| UnitTests | 41 | 41 | 41 | 0 | 0/0 | 7,746 s | Aprobado |
| Launcher.Tests | 4 | 4 | 4 | 0 | 0/0 | 14,269 s | Aprobado |
| IntegrationTests, sin benchmark durable | 143 | 143 | 143 | 0 | 0/0 | 284,055 s | Aprobado |
| DurableBenchmark, ejecutado aparte | 1 | 1 | 1 | 0 | 0/0 | 849,679 s | Aprobado |

La regresión regular descubrió y aprobó **188** pruebas en una ejecución acumulada. El benchmark se cuenta aparte como un caso aprobado; no se sumaron resultados focales ni cifras históricas. La ejecución de integración excluyó solo `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`.

### Recuperación abrupta y cancelación

El TRX acumulado contiene los seis casos del harness de proceso hijo:

| CRASH | Escenario ejecutado |
|---|---|
| 01 | `PersistedBeforeEnqueue` |
| 02 | `QueuedBeforeWorkerRead` |
| 03 | `RunningBeforeExecution` |
| 04 | `TransactionDuringPersistence` |
| 05 | `ResultsBeforeTerminalUpdate` |
| 06 | `CancelSignalledBeforePersistence` |

Resultado: **6/6 aprobados**, incluidos recuperación después del corte, ausencia de ejecución automática no solicitada, preservación de caché confirmada, integridad `ok` y claves foráneas vacías según las aserciones de las pruebas.

La suite acumulada también ejecutó las ventanas CANCEL-01..13 ya detalladas en `docs/verification/REL-02A.13.2B-github-cancellation-certification.md`. Se verificaron la cancelación tardía HTTP 409, conservación de la terminalidad correcta, liberación/reutilización de recursos, cancelación de escrituras SQLite no confirmadas, retención de caché confirmada y cierre/reinicio del runtime. `LauncherRuntimeShutdownTests.RuntimeExitStopsActiveGitHubWorkerReleasesDatabaseLockAndRestartsWithoutResume` aprobó como parte de las cuatro pruebas Launcher.Tests.

## Benchmark durable final

La prueba ejecutó 276 repositorios simulados, 8 fallos deliberados, concurrencias 1/2/3/5 y tres repeticiones por nivel. Cada repetición generó 277 solicitudes, persistió 276 repositorios y 804 items, terminó con `PartialSuccess` (268 correctos/8 fallidos), y verificó un job/run terminal, `PRAGMA integrity_check=ok` y `foreign_key_check` vacío desde una conexión SQLite independiente. Se usaron 12 bases temporales. La columna variabilidad es máximo menos mínimo.

| Concurrencia | Duraciones (ms) | Mediana | Min–máx | Variabilidad | Pico working set |
|---:|---|---:|---:|---:|---:|
| 1 | 54.882, 63.446, 63.883 | 63.446 | 54.882–63.883 | 9.001 | 234.070.016 B |
| 2 | 59.211, 65.777, 70.577 | 65.777 | 59.211–70.577 | 11.366 | 246.390.784 B |
| 3 | 72.245, 75.505, 85.717 | 75.505 | 72.245–85.717 | 13.472 | 255.787.008 B |
| 5 | 66.956, 69.496, 73.506 | 69.496 | 66.956–73.506 | 6.550 | 250.642.432 B |

| Concurrencia | Mediana histórica (ms) | Mediana actual (ms) | Diferencia |
|---:|---:|---:|---:|
| 1 | 51.750 | 63.446 | +22,6 % |
| 2 | 54.636 | 65.777 | +20,4 % |
| 3 | 48.139 | 75.505 | +56,8 % |
| 5 | 50.265 | 69.496 | +38,3 % |

Las cuatro medianas están por encima de las históricas. La concurrencia 3 y 5 son las mayores diferencias; en esos niveles incluso la medición mínima actual supera la mediana histórica. Las solicitudes, fallos, concurrencia efectiva, elementos persistidos y working set se mantuvieron dentro de la forma esperada del escenario. No se capturaron perfiles de CPU, disco, espera SQLite ni carga del sistema y no existe un umbral temporal de aceptación definido; por ello no se atribuye causa ni se declara una regresión funcional solo por el tiempo. Se deja documentada una **señal de latencia que merece seguimiento**. Se conserva el valor predeterminado de concurrencia 3 y no se hacen optimizaciones en este incremento.

No se midieron p50/p95 por request, tamaño final de SQLite ni desglose de tiempo en cola, HTTP y persistencia. Las métricas describen el simulador local, no latencia ni rate limit de GitHub real.

## Validaciones complementarias

- `npm run build`: aprobado; Vite de producción generó los assets.
- `npm run lint`: aprobado, sin diagnósticos.
- `dotnet ef migrations has-pending-model-changes --no-build ... --context ControlCenterDbContext`: aprobado; no hay cambios pendientes. La ejecución de herramienta EF normal advierte que `dotnet-ef 10.0.9` es anterior al runtime EF 10.0.13; el comando sin build completó correctamente.
- Migraciones versionadas: **19**. La suite acumulada incluye migración desde fixtures 14, 16 y 17, backup con WAL, rechazo de esquema futuro, fallos staging/promoción e integridad/FK.
- `dotnet list DeveloperControlCenter.sln package --vulnerable --include-transitive`: sin paquetes vulnerables reportados por los orígenes configurados.
- `npm audit --audit-level=low`: no pudo consultar advisories; `registry.npmjs.org` devolvió `ENOTFOUND`.
- React Doctor: no ejecutable por `ENOTFOUND registry.npmjs.org`; queda auxiliar pendiente, sin cambios de dependencias.
- Revisión del contrato HTTP 409 tardío: el endpoint devuelve conflicto si el job ya es terminal. La UI mantiene el polling de un job visto como activo y reemplaza el estado cuando consulta el terminal; el catch presenta el mensaje y no marca el job como cancelado. No se hizo inspección visual del frontend, reservada para REL-02A.14B.
- Escaneo de patrones de credenciales: los únicos avisos fueron una cadena literal de cabecera PEM en el informe histórico del ZIP (sin bloque ni material de clave) y el canario `ghp_...` sintético del `FakeRemote` de pruebas para comprobar su redacción. El canario aparece únicamente en `GitHubApiTests.cs`; no se identificaron credenciales reales, tokens de configuración ni claves privadas.
- `git diff --check`: aprobado después de la corrección de espacios finales en el informe histórico CRASH-01..06.

## Evidencia y límites

`summary.json` registra exit code 0 para build, los tres proyectos y benchmark; los TRX individuales tienen cero fallidas, omitidas o abortadas. Los archivos bajo `.artifacts` permanecen locales e ignorados por Git. Hashes SHA-256 de evidencia:

| Archivo | SHA-256 |
|---|---|
| `summary.json` | `3A3F1F6B7CF224FE6857F082FAB3D383B81CC7D43F07A1DABB508365D62D30FB` |
| `benchmark-summary.json` | `EBBE041D06A4CAEDC5EA73901127A83D57464458D7FC9DB2B045E2193A463D59` |
| `UnitTests.trx` | `F5AAF769D973CF781BCDEB9F4FBCEB87ECAA41DB1261514A76CD0D2F01ABEA9F` |
| `Launcher.Tests.trx` | `2E0B085B67AE0C101871BB9B4378827E338E69BCFA77BFF1F1D412E2DD00CB97` |
| `IntegrationTests.trx` | `9FD62498D1A124BEC143609CD6D313083266FAD319B4FB01FA9314CA8B315E95` |
| `DurableBenchmark.trx` | `9FA6345FC2C85E356B78F16E588623FF396A77601434839906F0B31EC643AEF3` |

No se certifica GitHub real, permisos efectivos de una instalación, revisión visual del launcher/frontend ni el paquete portable. El dictamen **COMPLETO** se limita al motor local bajo GitHub simulado y a los escenarios de persistencia cubiertos por esta suite. Se recomienda solicitar autorización separada para iniciar REL-02A.14A; no se inició ese trabajo.
