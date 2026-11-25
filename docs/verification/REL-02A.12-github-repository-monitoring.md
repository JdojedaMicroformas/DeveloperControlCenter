# REL-02A.12 — Catálogo y selección persistente de repositorios GitHub

## Resultado

Estado de implementación: **APROBADO EN PRUEBAS AUTOMATIZADAS; sin certificación real de GitHub**. Este informe separa evidencia simulada de cualquier verificación real; no se realizó acceso a GitHub real, a credenciales reales ni a SQLite Personal.

## Contratos implementados

- `POST /api/github/installations/{id}/discover`: lee el inventario autorizado, actualiza metadatos y reconcilia disponibilidad. No descarga PR/CI/actividad.
- `GET /api/github/installations/{id}/repository-catalog`: filtra/pagina en SQLite; filtros de nombre, privacidad, monitoreo, proyecto, stale, archivado y disponibilidad; páginas de hasta 100.
- `PUT /api/github/installations/{id}/repositories/monitoring` y `PUT /api/github/installations/{id}/repositories/{githubRepositoryId}/monitoring`: guardan preferencia local por lotes de hasta 300.
- `POST /api/github/installations/{id}/sync-monitored`, `POST /api/github/installations/{id}/sync-selected` y `POST /api/github/installations/{id}/projects/{projectId}/sync`: recuperan actividad para objetivos validados; max 300 por ejecución.
- `GET /api/github/projects/{projectId}/repositories/{githubRepositoryId}/local-repositories` y `PUT /api/github/installations/{id}/repositories/{githubRepositoryId}/local-links/{localRepositoryId}`: exploran y asocian repositorios locales dentro del proyecto y la instalación indicada.

La ruta `/api/github/installations/{id}/test` solo prueba acceso; no llena ni sincroniza el catálogo. No se cambian operaciones remotas de lectura.

## Persistencia

La migración `20261125012059_GitHubRepositoryMonitoring` agrega la selección, disponibilidad, metadatos y ámbito de proyecto. Conserva las filas y asociaciones ya existentes. Los repositorios preexistentes quedan `IsAvailableInInstallation=true`, `IsMonitored=false`; las instalaciones nuevas empiezan sin seleccionar repositorios. La migración agrega índices para disponibilidad/monitoreo y para el ámbito de ejecución.

Las pruebas de migración usan archivos SQLite temporales; la prueba cubre conservación de proyectos, 276 repositorios, items y links y que los repositorios existentes no se auto-monitorean. El total esperado tras la migración es 17 en el fixture de desarrollo; los fixtures anteriores de 14 migraciones se actualizan incrementalmente.

## Evidencia de validación

### Automatizada (HTTP simulado + SQLite temporal)

| Escenario | Estado | Evidencia |
|---|---|---|
| Descubrir 276 repositorios sin pedir actividad | APROBADO | Test HTTP simulado; FakeRemote registra 0 consultas de actividad durante discovery |
| Catálogo filtrado/paginado y resumen | APROBADO | Página de 25; total 276 y resumen coherente desde SQLite TestHost |
| Marcar 15 monitoreados y sincronizar solo esos | APROBADO | Se observaron 15 IDs únicos, todos pertenecientes al conjunto solicitado |
| Proyecto: repositorio asociado directamente y por componente | APROBADO | Run `Project` guarda `ScopeProjectId`; se consultaron solo los IDs 10000/10001, sin el repositorio no relacionado |
| Reinicio del host conserva selección | APROBADO | Segunda WebApplicationFactory sobre el mismo archivo SQLite temporal recuperó los 14 repositorios aún monitoreados |
| Error de descubrimiento conserva disponibilidad/caché | APROBADO | Fake remoto offline devolvió 503; los 276 siguieron disponibles y el contador stale no cambió |
| Descubrimiento exitoso marca ausente no disponible sin borrarlo | APROBADO | Repositorio omitido queda no disponible, con su fila y asociaciones locales preservadas |
| Nuevo repositorio no hereda selección y rename mantiene ID/preferencia | APROBADO | ID 10276 apareció sin monitoreo; el ID 10004 renombrado conservó su selección |
| Migración desde esquemas anteriores | APROBADO | Dos fixtures SQLite aislados (14 y 16 previas) conservan proyecto, 276 repositorios, item/link; ambos llegan a 17 migraciones con todos los existentes no monitoreados |
| Operaciones inválidas/ID no catalogado | APROBADO | El monitoreo de ID inexistente devuelve HTTP 404 sin mutar catálogo |

### Validaciones de build

- `dotnet build -c Release --no-restore -m:1`: aprobado, 0 advertencias y 0 errores.
- `npm run build`: aprobado; TypeScript y Vite generaron assets de producción.
- `npm run lint`: aprobado sin advertencias después de ajustar los efectos React.
- `dotnet ef migrations has-pending-model-changes --no-build --configuration Release --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api`: aprobado, sin cambios de modelo pendientes. EF CLI 10.0.9 informa que el runtime es 10.0.13.
- `dotnet test -c Release --no-build -m:1`: aprobado, 163 pruebas: 41 UnitTests, 119 IntegrationTests y 3 Launcher.Tests.
- Prueba focalizada A12: aprobada, 1/1; regresiones migración/alerta: aprobadas, 3/3.
- `git diff --check`: aprobado sin errores de whitespace.
- React Doctor (`npx -y react-doctor@latest . --verbose --diff`): no ejecutable; npm reportó `ENOTFOUND registry.npmjs.org`. No se modificaron dependencias. Build y lint locales sí pasaron.

## Límites

La sincronización real corporativa no forma parte de esta certificación y no se repitió. El simulador comprueba el alcance y la persistencia, no permisos efectivos del GitHub App. La latencia, requests totales, uso de memoria y concurrencia operativa permanecen para REL-02A.13; el upsert de catálogo ahora precarga repositorios/links y raíces locales por lote para evitar consultas repetidas por cada remoto. React Doctor quedó bloqueado por DNS. El checkpoint se conserva bajo `.checkpoints`, excluido intencionalmente de Git por la política vigente.
