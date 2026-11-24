# REL-02A.10 — Observabilidad y diagnóstico de sincronización GitHub

- **Rama:** `feature/REL-02-integrations-certification`
- **Base:** `bb18df985e64a03cd02f1b928583bc7ce850d602`
- **Fecha:** 2026-11-24
- **Alcance:** instrumentación, historial local de sync y diagnósticos React. No se ejecutó sync real.
- **Dictamen:** COMPLETO para REL-02A.10. La validación auxiliar React Doctor quedó pendiente por DNS; la certificación real está explícitamente fuera del alcance.

## Cambios

Se agregaron `GitHubSyncRun` y `GitHubSyncOperationResult`, más la migración EF Core `GitHubSyncDiagnostics`. La ejecución tiene Correlation ID; las operaciones agregan solicitudes/páginas/reintentos por repositorio y operación, duración, resultado, error seguro, HTTP status y metadatos rate-limit/request ID disponibles. No se guarda un renglón por request exitoso.

La migración es aditiva: agrega tablas de ejecuciones/resultados e índices/relaciones y no transforma la caché anterior. La suite valida migración desde fixtures SQLite con datos previos, integridad y recuperación; ninguna base Personal se abrió o migró. La versión anterior rechaza por seguridad un esquema más nuevo, por lo que no debe apuntarse a la base ya migrada. La reversión del binario requiere cerrar DCC y restaurar manualmente un respaldo SQLite validado, conservando la base posterior como evidencia. No se configuró downgrade automático.

La clasificación contextual incluye credenciales, permisos, rate limit primario/secundario cuando la señal existe, no encontrado/inaccesible, repo vacío confirmado, validación, servicio remoto, red, timeout, cancelación, persistencia y desconocido. Los cuerpos remotos no se devuelven ni persisten. El UI tiene resumen, historial paginado por instalación, filtros por categoría y detalle paginado de operación.

El sync conserva la caché previa cuando falla un repo y no avanza `LastSuccessfulSyncAtUtc` en parcial. La estrategia secuencial y el retry actual no se ampliaron. Se documentó el límite de diagnóstico si SQLite no permite guardar ni siquiera el resultado de persistencia.

Los endpoints de consulta son `GET /api/github/installations/{id}/sync-runs`, `GET /api/github/installations/{id}/sync-diagnostics/summary`, `GET /api/github/sync-runs/{runId}` y `GET /api/github/sync-runs/{runId}/operations`. Historial y operaciones están paginados; operaciones admite filtro de categoría.

## Pruebas y evidencia

| Validación | Resultado | Evidencia |
|---|---|---|
| Build .NET Release | APROBADO | `dotnet build -c Release --no-restore -m:1`: 0 advertencias, 0 errores |
| Suite .NET completa | APROBADO | `dotnet test -c Release --no-build -m:1`: 155 pruebas aprobadas (41 unitarias, 111 integración, 3 launcher), 0 fallidas. Requiere ejecución fuera del sandbox restringido por conexión de VSTest/testhost |
| Regresión de migración segura | APROBADO | 28 pruebas enfocadas aprobaron después de actualizar expectativas del esquema a 15 migraciones; incluye recuperación SQLite y credenciales ausentes |
| Escala simulada 276/8 | APROBADO | Prueba API real local con `WebApplicationFactory`, dos sincronizaciones simuladas y SQLite temporal; 276 repositorios, 268 exitosos, 8 fallidos individualizados, 8 stale y caché conservada para los 276 |
| Frontend build | APROBADO | `npm run build` generó React y assets integrados en `src/DeveloperControlCenter.Api/wwwroot` |
| Frontend lint | APROBADO | `npm run lint` sin diagnósticos |
| React Doctor | NO VERIFICADO | `npx react-doctor@latest . --verbose --diff` falló con `ENOTFOUND registry.npmjs.org`; no se cambiaron dependencias ni configuración |
| Migración/model check | APROBADO | `dotnet ef migrations has-pending-model-changes ... --configuration Release --no-build`: sin cambios pendientes. EF tools 10.0.9 es anterior al runtime 10.0.13 |
| API HTTP simulada | APROBADO | `WebApplicationFactory`, `IGitHubRemoteClientFactory` simulado y ruta SQLite temporal; contrato de diagnóstico, error parcial, categoría y redacción comprobados |
| `git diff --check` | APROBADO | Sin errores de espacios/formato |
| Certificación GitHub real | No ejecutada | Prohibida en este incremento |
| SQLite Personal | No utilizada | Se usaron bases de Testing; no se detuvo la instalación Personal |
| Evidencia visual del frontend | No disponible | Validación automatizada build/lint; no se abrió navegador con datos personales |

## Seguridad

Las operaciones HTTP conservan el host HTTPS `api.github.com`; no se registran cuerpos completos, Authorization, cookies ni credenciales. Los request IDs/rate headers se admiten nulos o inválidos como ausentes. La categoría `EmptyRepository` requiere la operación `ListCommits` y una señal textual específica en memoria; un 409 de cualquier otra operación se queda indeterminado.

## Riesgos y límites

- El total de intentos se mide desde callback por request real; una falla al persistir puede impedir guardar el propio diagnóstico.
- La tasa de crecimiento histórica no está medida; no hay borrado automático y se requiere evaluar retención con datos sintéticos.
- La historia de ejecución no impide dos sync simultáneos; single-flight queda fuera de este incremento.
- Códigos/headers faltantes no se inventan y se muestran como no disponibles.
- La UI muestra solo la primera página de ejecuciones actualmente; el endpoint admite `page`, pero la navegación de páginas de ejecución se deja como mejora si el historial lo requiere.

## Resultado final

La implementación y sus pruebas aisladas están aprobadas. Se corrigieron dos defectos/regresiones durante la verificación: (1) SQLite no ordenaba `DateTimeOffset` en consultas de historial, resuelto almacenando `StartedAtUtc` como Unix milliseconds (`INTEGER`); (2) una clave ausente fallaba antes del manejo que actualiza estado/caché, ahora queda registrada como fallo local `LoadCredential`, marca la caché stale y conserva sus filas. Las expectativas de pruebas de arranque se actualizaron de 14 a 15 migraciones.

El escenario requerido de 276 repositorios con ocho fallos fue simulado en 1 min 41 s: el endpoint conserva el resultado parcial y permite identificar los ocho repositorios por ID/operación/categoría; los otros 268 quedan frescos y todos conservan su caché. Esto no demuestra el tiempo de una sincronización GitHub real ni revela la causa de los ocho fallos corporativos originales.

El primer `dotnet test` dentro del sandbox no pudo conectar al proceso testhost. La repetición autorizada fuera de ese aislamiento pasó la suite completa. No se ejecutó sincronización real ni se accedió a SQLite Personal. React Doctor queda pendiente por resolución DNS del registry npm.
