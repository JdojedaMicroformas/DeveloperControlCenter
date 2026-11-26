# REL-02A.14B.3 — Regresión acumulada de la corrección SQLite

**Dictamen:** COMPLETO
**Candidato portable 0.1.4:** APTO PARA GENERAR
**Rama:** `feature/REL-02-integrations-certification`
**Commit probado:** `a402defcf32f983528da029aeccdf1fd5a3aaf07`
**Fecha de certificación:** 26 de noviembre de 2026

## Resumen

La corrección de promoción SQLite pasó la regresión acumulada. Las tres suites aprobadas suman **196/196 pruebas**: UnitTests 41/41, Launcher.Tests 4/4 e IntegrationTests 151/151. El benchmark durable `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency` fue la única exclusión; el benchmark sintético `Synthetic276RepositoryConcurrencyBenchmarkReportsRepeatedMeasurements` sí se ejecutó y pasó.

La ejecución inicial de integración en este entorno tuvo una falla en `CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission` (409 en lugar de 204). Una ejecución aislada posterior agotó un timeout. Las evidencias aportadas de PowerShell normal muestran el caso aislado aprobado y una suite acumulada completa aprobada. El resultado confirma intermitencia, pero no demuestra que el entorno de Codex fuera su causa. No se modificó código funcional ni se ocultó la falla anterior.

## Evidencia de pruebas

| Suite | Descubiertas/ejecutadas | Aprobadas | Fallidas | Omitidas/abortadas | Evidencia |
|---|---:|---:|---:|---:|---|
| UnitTests | 41/41 | 41 | 0 | 0/0 | `.artifacts/rel-02a-14b-3/test-results/UnitTests-manual.trx`; salida de PowerShell compartida por el usuario; exit code 0. |
| Launcher.Tests | 4/4 | 4 | 0 | 0/0 | `.artifacts/rel-02a-14b-3/test-results/Launcher.Tests.trx`; ejecución en el commit probado; exit code 0. |
| IntegrationTests | 151/151 | 151 | 0 | 0/0 | `.artifacts/rel-02a-14b-3/manual/integration-manual.trx`; ejecución manual reportada con exit code 0 y duración 00:03:19.7644913. |
| Cancelación SQLite aislada | 1/1 | 1 | 0 | 0/0 | `.artifacts/rel-02a-14b-3/manual/sqlite-cancel-isolated.trx`; el caso focal pasó en 6.6607421 s. No se suma como prueba adicional al total acumulado porque también está incluido en IntegrationTests. |
| **Total acumulado** | **196/196** | **196** | **0** | **0/0** | Suma de las tres suites completas, sin sumar la repetición focal aislada. |

En IntegrationTests, el TRX contiene 151 definiciones y 151 resultados. El método `CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission` pasó en 2.6569336 s. También pasaron las 38 pruebas `SqliteSafeStartupTests`, 2 `GitHubMigrationTests`, 5 `SqliteIsolationTests` y los 6 escenarios `WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry`.

El benchmark durable excluido no aparece entre las definiciones ni los resultados del TRX; el benchmark sintético aparece aprobado. La exclusión se limita al método especificado en el comando de filtro. No se repitió el benchmark durable.

Hashes SHA-256 de TRX manuales:

- `integration-manual.trx`: `023382831CA75CD4FA07C80D1957EE1737E6B9FFC1AFB7B4E0FA87101A9F8769`
- `sqlite-cancel-isolated.trx`: `FE107367FBDD1FA4D981383845CAA0D64D994F2910667FA7CD5240CA397F6E5D`

Los logs diagnósticos asociados permanecen junto a los TRX bajo `.artifacts/rel-02a-14b-3/manual/`; no se alteraron evidencias anteriores.

## Intermitencia observada

1. La primera suite IntegrationTests ejecutada por el agente terminó 150/151. El fallo fue `CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission`: esperaba HTTP 204 y recibió HTTP 409.
2. La repetición aislada en el mismo entorno falló al esperar `PersistenceCancellationObserved` después de 15 segundos.
3. El usuario ejecutó el caso aislado desde PowerShell normal: 1/1 aprobado, exit code 0.
4. El usuario ejecutó la suite IntegrationTests desde PowerShell normal: 151/151 aprobadas, exit code 0, duración 00:03:19.7644913.

La revisión del diff desde `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab` confirma que el cambio funcional GitHub solo evita que el worker de cola acceda a tablas de durabilidad cuando el host no alcanzó readiness; no modifica `CancelAsync`, el test de cancelación ni `GitHubApplicationService`. La prueba focal usa bloqueos temporales SQLite y barreras deterministas, pero sus ejecuciones observadas fueron discrepantes. Se registra el riesgo residual como intermitencia no explicada; no hay evidencia suficiente para atribuirla definitivamente al sandbox ni para concluir una regresión funcional reproducible.

## Revisión del alcance desde 0099f7a4

Los cambios acumulados se limitan a:

- **Versionado/empaquetado:** procedimiento portable y metadata de versión 0.1.3.
- **Documentación:** ADR-0008, informes y guías relacionadas.
- **Persistencia SQLite:** backup online, staging, migración y validación previa a promoción, preparación de journal/checkpoint, comprobación de exclusividad y validación posterior.
- **Arranque y errores:** readiness explícita, manejo de fallo seguro y apagado de la cola sin consultar tablas aún inexistentes.
- **Pruebas:** escenarios de recuperación, WAL, backup, promoción, fallos y procesos abruptos.

No se añadieron funcionalidades de negocio ni migraciones EF Core. El grafo de dependencias de `package.json` y `package-lock.json` coincide con la fuente portable 0.1.3 (`f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`); el cambio respecto a `0099f7a4` es únicamente la versión declarada `0.0.0` → `0.1.3`. No hubo cambios en archivos de proyecto NuGet.

## Validaciones acumuladas

| Validación | Resultado | Observaciones |
|---|---|---|
| `dotnet build DeveloperControlCenter.sln -c Release --no-restore` | APROBADO | Ejecución directa completada; siete proyectos, cero advertencias y cero errores. Dos intentos anteriores con redirección/envoltura de salida mostraron un fallo genérico con 0/0; una ejecución directa posterior pasó. Se conserva el intento fallido en `.artifacts/rel-02a-14b-3/build-release-redirect-attempt.log`; no se atribuye causalidad. |
| `npm run build` | APROBADO | TypeScript y Vite Production completaron. Assets emitidos en `src/DeveloperControlCenter.Api/wwwroot`. |
| `npm run lint` | APROBADO | Oxlint, exit code 0. |
| `dotnet ef migrations has-pending-model-changes --no-build --configuration Release --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api` | APROBADO | “No changes have been made to the model since the last migration.” Herramienta EF 10.0.9 frente a runtime 10.0.13, advertencia conocida. |
| Conteo de migraciones | APROBADO | `dotnet ef migrations list` enumeró exactamente 19. El `DesignTimeDbContextFactory` usa `Data Source=:memory:`; la etiqueta Pending de esa lista describe esa conexión efímera y no afirma el estado de una base personal. |
| `git diff --check` | APROBADO | Sin errores. |
| npm/NuGet audit | No repetido | Dependencias sin cambios respecto al paquete 0.1.3; se conserva evidencia de auditoría histórica. No se actualizaron paquetes. |
| React Doctor | No repetido | Validación auxiliar; no hubo cambios React funcionales. |

## Revisión de seguridad de persistencia

- `SqliteDatabaseLock.Acquire` usa ruta canónica y `FileShare.None`; `DatabaseMigrationHostedService.StartingAsync` adquiere el lease antes de la inicialización y lo conserva durante el host. Los caminos de fallo, `StopAsync` y `Dispose` lo liberan.
- Las bases existentes se validan antes de migrar. Un historial ausente o migraciones desconocidas/más nuevas detienen el arranque sin migración ni restauración automática.
- El backup usa `Microsoft.Data.Sqlite` `BackupDatabase` desde conexión de solo lectura sin pooling; verifica `integrity_check` y `foreign_key_check`. La migración corre sobre staging; se valida integridad, historial de migraciones y preservación de datos antes de promover.
- La preparación de promoción exige checkpoint WAL completo (`busy == 0` y todos los frames checkpointed), cambio efectivo a journal `DELETE`, integridad y exclusividad de archivos principales/sidecars. No se borran WAL/SHM manualmente.
- La promoción existente usa `File.Replace` solo en Windows. El fallo de reemplazo o de validación posterior no restaura automáticamente ni elimina backup/staging. Las pruebas cubren un handle externo introducido en el punto previo a File.Replace, WAL con filas confirmadas, fallos de promoción y recuperación.
- Los logs de startup contienen etapa, tipo de excepción, HResult y códigos SQLite; omiten detalles sensibles. No se registran cadenas de conexión, contenido de base, sentencias SQL de usuario ni secretos.
- Las suites usaron fixtures SQLite temporales. No se accedió a SQLite Personal, a las bases originales del incidente, a Credential Manager real, ni a servicios GitHub/Jira. Las herramientas EF de diseño usaron SQLite `:memory:`.

## Resultado

Se satisfacen las validaciones obligatorias de software y persistencia para este incremento. La intermitencia inicial se conserva como riesgo residual visible, con repetición manual aislada y acumulada aprobadas. El resultado no certifica la ejecución del paquete portable 0.1.4 ni autoriza su distribución: únicamente declara que el código está **APTO PARA GENERAR CANDIDATO PORTABLE 0.1.4**.
