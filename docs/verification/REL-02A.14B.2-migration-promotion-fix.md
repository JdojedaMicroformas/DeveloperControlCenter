# REL-02A.14B.2 — Corrección segura de promoción SQLite

**Dictamen: COMPLETO para la corrección y regresión local de migración/promoción.** La suite acumulada de REL-02A.13.2C y el benchmark no se repitieron, conforme al alcance. No se generó ni probó un ZIP nuevo.

## Línea base, alcance y seguridad

- Rama: `feature/REL-02-integrations-certification`.
- Commit base: `9fae9ba12e72cb37e31edb50c6a4a3b6985e1718`.
- Cambios limitados al arranque/migración SQLite, cierre de la cola GitHub, pruebas y documentación ADR.
- Las pruebas utilizaron exclusivamente directorios temporales únicos y SQLite sintética.
- No se abrió, modificó ni restauró la base Personal o las bases originales del incidente. La fixture y evidencias de REL-02A.14B.1 permanecen intactas.
- No se cambiaron dependencias, esquema EF, migraciones, ZIP 0.1.2/0.1.3, ni configuración de GitHub/Jira.

## Hallazgo y origen de sidecars

REL-02A.14B.1 reprodujo que el guard anterior interpretaba `File.Exists(db-wal)` o `File.Exists(db-shm)` como conexión abierta. La fixture estaba sana; la excepción se lanzaba antes de `File.Replace` aunque WAL estuviera vacío.

En la prueba PROM-02 se observó el staging inmediatamente después de migrar y validar: SQLite había dejado `-wal` de 0 bytes y `-shm` presente. El staging deriva de un Online Backup de una base cuyo journal mode era WAL, y a continuación EF Core y los validadores abrieron conexiones SQLite. Esta secuencia explica que SQLite genere o conserve los sidecars, pero la prueba no instrumenta cada conexión para establecer cuál creó primero cada archivo. Después de checkpoint, journal transition y disposición, la promoción valida acceso exclusivo sobre la base y sidecars presentes; no deduce seguridad por el tamaño del WAL.

## Implementación

El inicializador prepara el staging y la base activa en fases separadas antes de promover:

1. Abre una conexión SQLite dedicada con `Pooling=False` y `busy_timeout=0`.
2. Ejecuta `PRAGMA wal_checkpoint(TRUNCATE)` y lee las tres columnas (`busy`, log frames, checkpointed frames). Un resultado ocupado o incompleto aborta.
3. Cambia a `PRAGMA journal_mode=DELETE`, exige el valor efectivo `delete` y valida integrity/FK con esa misma conexión.
4. Dispone la conexión, inspecciona existencia/tamaño de WAL y SHM y prueba abrir en Windows la base y los sidecars presentes con `FileShare.None`. No borra archivos.
5. Solo después prepara la otra base. Para la activa, la transición de journal mode y el chequeo de acceso detectan conexiones incompatibles; cualquier duda deja intacta la base lógica y conserva backup/staging.
6. Ejecuta `File.Replace` (o `File.Move` para una base nueva), vuelve a validar integrity/FK e historial completo de migraciones. Un fallo posterior no restaura automáticamente: el backup queda preservado.

Se retiró `SqliteConnection.ClearAllPools()` global del migrador y del error de backup. Las conexiones de migración/backup usan `Pooling=False`; una base independiente no debe perder conexiones activas por una actualización de otra ruta.

En el apagado, `GitHubSyncJobQueue` solo persiste su cola cuando `HostReadiness.IsReady` es verdadero. Si la inicialización falla antes de crear las tablas nuevas, el cierre omite esa consulta. El error primario se conserva como `InnerException`; el log estructurado contiene fase/suboperación, tipo, HResult y códigos SQLite sin mensaje libre, ruta, connection string ni datos de negocio.

## Pruebas PROM

| ID | Escenario | Resultado | Evidencia |
|---|---|---|---|
| PROM-01 | Base anterior sin WAL activo, migración 14→19 y conservación | APROBADO | `PendingMigrationIsStagedBackedUpAndPreservesExistingRows`; fuente, backup y relaciones revisados. |
| PROM-02 | Staging con WAL 0 bytes y SHM presente | APROBADO | `WalDatabaseWithCommittedRowsIsPreparedAndPromotedWithoutLosingData`; ambos sidecars observados antes de preparar, sin manipulación manual; promotion real en Windows. |
| PROM-03 | Filas confirmadas en WAL | APROBADO | La prueba PROM-02 consulta la fila después de promover; integrity/FK y 19 migraciones correctos. |
| PROM-04 | Conexión/writer externo activo | APROBADO | `PendingMigrationWithActiveWalConnectionStopsBeforePromotionAndRetriesAfterRelease` y `CheckpointBusyFromExternalWriterFailsClosedAndKeepsOriginalData`; no promueve mientras la conexión bloquea. Tras liberarla, reintenta correctamente. |
| PROM-05 | Checkpoint ocupado | APROBADO | La prueba de writer exige excepción de checkpoint `busy/incomplete`; base, backup y staging conservados, sin reemplazo. |
| PROM-06 | Pooling y base independiente | APROBADO | `MigrationPreparationDoesNotClearPoolsForAnIndependentDatabase`; la conexión a otra SQLite sigue operativa durante la migración; liberación de pool selectiva al limpiar la fixture. |
| PROM-07 | `File.Replace` falla por handle externo | APROBADO | `FileReplaceFailureKeepsOriginalBackupAndValidatedStaging`; fallo efectivo de `File.Replace`, fuente en 2 migraciones, backup en 2 y staging válido en 19. |
| PROM-08 | Validación posterior falla | APROBADO | `FailedPostPromotionIntegrityValidationKeepsBackupAndDoesNotRestoreAutomatically`; corrupción sintética inyectada solo en fixture después del replace, se detecta, backup retenido y sin restore automático. |
| PROM-09 | Reinicio después de fallo | APROBADO | `ControlledFailureLeavesAValidatedRecoverableState` reinicia host sobre fixtures; estados recuperables verificados. |
| PROM-10 | Error secundario de apagado | APROBADO con límite | `GitHubQueueShutdownDoesNotQueryDurabilityTablesWhenStartupNeverReachedReadiness` comprueba esquema de 14 migraciones sin tabla de jobs; el apagado no genera la consulta secundaria. El log histórico no retuvo inner stack, así que el mensaje exacto de aquel incidente no pudo reconstruirse. |
| PROM-11 | Esquemas 14, 16 y 17 hacia 19 | APROBADO | Teoría `RepositoryMonitoringMigrationPreservesDataAndLeavesExistingRepositoriesUnmonitored`. |
| PROM-12 | Interrupción abrupta del proceso hijo | APROBADO | Teoría `AbruptChildTerminationLeavesRecoverableFilesAndHostCanRestart`, incluyendo fases anterior y posterior a la promoción y validación posterior. |

La suite final `SqliteSafeStartupTests` terminó **38/38 aprobadas**, incluyendo PROM-07 de fallo efectivo de `File.Replace`. Los tests de copia/migración/aislamiento terminaron 7/7; Launcher.Tests 4/4.

## Validaciones ejecutadas

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: correcto, 0 advertencias y 0 errores.
- `dotnet test ...IntegrationTests... --filter "FullyQualifiedName~SqliteSafeStartupTests"`: 38/38, corrida final.
- `dotnet test ...IntegrationTests... --filter "FullyQualifiedName~GitHubMigrationTests|FullyQualifiedName~SqliteIsolationTests"`: 7/7.
- `dotnet test ...Launcher.Tests...`: 4/4.
- EF Core `migrations has-pending-model-changes`: **no hay cambios de modelo**. Herramienta 10.0.9 advierte runtime 10.0.13; no se actualizaron herramientas.
- `git diff --check`: correcto antes del registro documental; repetir al cerrar el commit.
- No se ejecutó la regresión acumulada completa, benchmark, React, ni React Doctor por no pertenecer a este cambio.

## Excepción secundaria y riesgos residuales

El estado `HostReadiness=false` durante startup abortado evita que el queue worker consulte `GitHubSyncJobs`, tabla que puede faltar en una base antigua. El test reproduce ese esquema y verifica el apagado seguro. La causa de la excepción secundaria histórica es consistente con ese query prematuro, pero el log original no tenía stack/código y no se atribuye certeza retrospectiva absoluta.

El lock por ruta coordina instancias DCC; procesos SQLite ajenos no comparten ese lock. Checkpoint, cambio de journal mode y pruebas de acceso exclusivo fallan de forma segura ante las conexiones detectadas. Persiste una ventana de carrera teórica entre liberar la prueba de acceso de Windows y la llamada a `File.Replace`; no se probó un proceso externo hostil que intente abrir el archivo exactamente en ese intervalo. La protección no se debilita y la sustitución real se verificó en Windows con tests aislados.

En una base activa que estaba en WAL, el checkpoint y la transición a `DELETE` pueden quedar aplicados a la base original si después falla `File.Replace`. Las pruebas confirman que registros/relaciones originales se conservan y el backup queda válido; no se promete que el archivo binario ni el journal mode permanezcan iguales byte por byte tras completar la preparación. No se restaura automáticamente el modo previo.

No se publicó un candidato portable nuevo ni se ejecutó upgrade contra una base Personal. La certificación funcional del EXE/ZIP tras este cambio queda fuera de este incremento y deberá hacerse en una etapa autorizada.

## Archivos modificados

- `src/DeveloperControlCenter.Api/DatabaseMigrationHostedService.cs`
- `src/DeveloperControlCenter.Api/GitHubSyncJobQueue.cs`
- `src/DeveloperControlCenter.Api/SqliteStartupFaultInjection.cs`
- `src/DeveloperControlCenter.Infrastructure/Persistence/SqliteDatabaseBackup.cs`
- `tests/DeveloperControlCenter.IntegrationTests/SqliteSafeStartupTests.cs`
- `docs/decisions/0008-sqlite-isolation.md`
- `docs/release/REL-02-test-matrix.md`
- `.checkpoints/REL-02A.14B.2-sqlite-promotion.md` (local; excluded from Git)
