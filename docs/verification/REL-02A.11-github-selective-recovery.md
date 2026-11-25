# REL-02A.11 — Estados parciales y recuperación selectiva GitHub

- **Rama:** `feature/REL-02-integrations-certification`
- **Base:** `f1414d0ebd97f6c9b62bbb7cfe02024538788e98`
- **Alcance:** estados independientes de conexión/sincronización, recuperación selectiva y recuperación de ejecuciones interrumpidas.
- **Dictamen:** **COMPLETO** para el alcance técnico simulado de REL-02A.11.
- **GitHub real:** no ejecutado en este incremento; no es evidencia de certificación remota.
- **SQLite Personal:** no utilizada ni modificada.

## Implementación

Se reutilizaron las entidades de diagnóstico de A.10 (`GitHubSyncRun` y `GitHubSyncOperationResult`). La ejecución registra modo (`Full`, `SelectedRepositories` o `StaleRepositories`) y el snapshot de IDs objetivo. Se agregó `LastSuccessfulSyncAtUtc` por repositorio; el éxito de una recuperación selectiva no cambia `LastSuccessfulSyncAtUtc` ni `LastFullSyncAtUtc` de la instalación.

La conexión se actualiza solo con evidencia de autenticación/acceso. Un error parcial de contenido mantiene `Connected`; los errores de credencial/permisos se reflejan como `InvalidCredentials`/`InsufficientPermissions`. Las corridas históricas conservan `Succeeded`, `PartialSuccess`, `Failed`, `Cancelled` e `Interrupted` sin reinterpretar la corrida global previa cuando se repara una caché.

La migración `20261124233711_GitHubSelectiveRecovery` es la migración número 16. Agrega modo/targets, fecha por repositorio y un índice único filtrado que permite solo una corrida `Running` por instalación. Al arrancar, las ejecuciones anteriores que quedaron `Running` se marcan `Interrupted` y solo se stalea el ámbito registrado. Las pruebas de actualización parten de fixtures aislados en los esquemas de 14 y 15 migraciones; no se abrió ni migró Personal.

## API

| Método y ruta | Comportamiento |
|---|---|
| `POST /api/github/installations/{id}/repositories/{githubRepositoryId}/retry` | Reintenta un repositorio validado para esa instalación. |
| `POST /api/github/installations/{id}/repositories/retry` | Reintenta selección de 1 a 300 IDs; deduplica entradas repetidas. |
| `POST /api/github/installations/{id}/retry-stale` | Reintenta stale de la instalación; más de 300 requiere selección explícita. |
| `GET /api/github/installations/{id}/sync-status` | Devuelve estado de conexión, última corrida global, último éxito global, última recuperación, stale count, ejecución activa y rate reset. |
| `GET /api/github/repositories?installationId={id}` | Filtra repositorios cacheados por instalación. |

Las operaciones inválidas se validan en backend; conflictos de ejecución activa responden `409` y un rate limit vigente responde `429`. Los endpoints conservan las protecciones HTTP locales existentes. Las operaciones remotas son consultas de lectura y la autorización compartida valida la pertenencia antes de solicitar contenido únicamente para los objetivos.

## Evidencia automatizada

Todos los casos siguientes usan `WebApplicationFactory`, GitHub simulado y SQLite temporal. No se hicieron requests a GitHub real.

| Escenario | Resultado y evidencia |
|---|---|
| Escala principal: 276 repositorios | 268 correctos, 8 stale, corrida `PartialSuccess`; caché anterior conservada. La recuperación solicitó contenido exactamente para los 8 IDs, resolvió stale y mantuvo intacta la fecha global de éxito y el estado histórico de la corrida Full. |
| Recuperación parcial | De 8 objetivos, 5 se recuperan y 3 permanecen stale; reintentar stale procesa solo los 3 restantes. |
| Fallo selectivo total | Todos los objetivos fallidos permanecen stale con caché conservada y resultado `Failed`. |
| IDs duplicados/cruzados | Duplicados se colapsan; IDs de otra instalación se rechazan y no reciben consultas de contenido. |
| Rate limit activo | La selección se rechaza antes de solicitudes remotas de contenido y devuelve el límite vigente. |
| Ejecución concurrente | Dos corridas incompatibles para una instalación no coexisten; la segunda recibe conflicto. El índice SQLite respalda la exclusión. |
| Cancelación | La corrida selectiva queda `Cancelled`, libera el estado activo y deja stale la caché afectada. |
| Reinicio durante ejecución | La corrida queda `Interrupted` al iniciar el host; targets y elementos afectados permanecen stale, sin llamadas remotas de recuperación. |
| Sin credencial | La API devuelve `401`, conexión `InvalidCredentials`, registra el diagnóstico seguro y conserva los elementos cacheados stale. |
| Integridad/migración | Fixtures de 14 y 15 migraciones preservan registros y pasan integridad/claves foráneas en las pruebas de migración. |

Los errores observados en la primera ejecución completa revelaron dos regresiones: la ausencia de clave privada ocurría antes del bloque común de clasificación y dejaba la conexión `Connected`; además, una corrida Full con un repositorio y fallo de contenido se clasificaba `Failed` frente al contrato histórico parcial. Se incorporó la carga de credencial al mismo manejo de errores de acceso y se preservó `PartialSuccess` para fallas de contenido en una corrida Full. Las dos pruebas de regresión pasaron individualmente y luego pasó la suite completa.

## Validaciones finales

| Comando | Resultado |
|---|---|
| `dotnet build -c Release --no-restore -m:1` | APROBADO; 0 advertencias, 0 errores. |
| `dotnet test -c Release --no-build -m:1` | APROBADO; **162/162**: 41 unitarias, 118 integración, 3 launcher. SQLite temporal y GitHub simulado. |
| `npm run build` | APROBADO; TypeScript y Vite production build. |
| `npm run lint` | APROBADO sin diagnósticos. |
| `dotnet ef migrations has-pending-model-changes --no-build --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api` | APROBADO; no hay cambios pendientes del modelo. El tooling 10.0.9 avisó que es anterior al runtime 10.0.13. |
| `git diff --check` | APROBADO; solo advertencia de conversión LF/CRLF de Git para el plan Markdown. |
| `npx --yes react-doctor@latest .` | NO EJECUTADO: bloqueado por `ENOTFOUND registry.npmjs.org`; no se alteraron dependencias. |

## Límites

- No se certificaron credenciales, permisos ni datos de GitHub reales; prohibido por el alcance de esta fase.
- React Doctor queda pendiente hasta que DNS/registry esté disponible.
- El endpoint de recuperación es una petición síncrona; la cancelación utiliza el `CancellationToken` HTTP, sin endpoint separado de cancelación ni stream de progreso.
- No hay paralelismo entre repositorios ni selección persistente monitoreada.
- El límite de recuperación es 300 repositorios por ejecución.

## Archivos principales

- Dominio/contratos/servicio: `GitHubEntities.cs`, `GitHubContracts.cs`, `GitHubApplicationService.cs`.
- API y recuperación al reiniciar: `GitHubEndpoints.cs`, `DatabaseMigrationHostedService.cs`.
- Persistencia y migración: `ControlCenterDbContext.cs`, `20261124233711_GitHubSelectiveRecovery.cs`, snapshot de modelo.
- UI: `GitHubPage.tsx`, `api.ts`, `github.css`.
- Pruebas: `GitHubApiTests.cs`, `SqliteSafeStartupTests.cs`.

No se hizo merge, no se accedió a SQLite Personal y no se ejecutaron sincronizaciones reales.
