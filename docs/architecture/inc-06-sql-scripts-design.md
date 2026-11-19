# INC-06 — Registro y control local de scripts SQL

**Estado:** implementado en `feature/INC-06-sql-scripts`; pendiente de revisión e integración. Esta funcionalidad registra archivos y declaraciones locales. No ejecuta SQL ni se conecta a SQL Server.

## Modelo

Las entidades de dominio son `SqlScript`, `SqlScriptRevision`, `SqlScriptRepository`, `ReleaseSqlScript`, `ReleaseSqlScriptDependency`, `SqlScriptExecution`, `SqlScriptExecutionEvent` y `SqlScriptExecutionEvidence`. Reutilizan `Project`, `Repository`, `ProjectComponent`, `Release` y `Environment`; no duplican esos conceptos.

`SqlScript` identifica el activo lógico; una revisión inmutable identifica el contenido por SHA-256 calculado sobre los bytes originales (sin normalizar finales de línea ni encoding). SQLite almacena hash, tamaño, encoding y ruta relativa, nunca el cuerpo SQL. Una release incluye como máximo una revisión de cada script. El orden usa ordinal explícito y debe respetar el DAG de dependencias. Una dependencia solo se satisface con un `Succeeded` declarado para la revisión exacta; `Skipped` y `NotApplicable` no la satisfacen.

Los intentos por ambiente son append-only y llevan secuencia local para ordenar de forma determinista aunque las fechas declaradas lleguen fuera de orden. Cada evento conserva por separado fecha declarada y fecha de captura local. `Skipped` requiere justificación; `NotApplicable` es un estado distinto. Los estados son declaraciones locales, no verificaciones del servidor. Evidencias y eventos pueden agregarse tras cerrar una release, sin alterar su composición. Revisiones, inclusiones cerradas, eventos y evidencias están protegidos mediante restricciones SQLite y triggers.

## API implementada

- `GET /api/sql-scripts?projectId=&repositoryId=&search=` — búsqueda de catálogo.
- `POST /api/sql-scripts` — crear identidad y asociación a un repositorio catalogado.
- `POST /api/sql-scripts/{id}/scan` — leer archivos `.sql` bajo el repositorio asociado y registrar hashes nuevos.
- `GET /api/sql-scripts/{id}/revisions` — revisiones inmutables.
- `GET /api/deployments/releases/{releaseId}/sql-scripts` — composición y dependencias de scripts de release.
- `POST /api/deployments/releases/{releaseId}/sql-scripts` — incluir una revisión exacta.
- `POST /api/deployments/releases/{releaseId}/sql-scripts/{inclusionId}/dependencies` — agregar dependencia.
- `POST /api/sql-scripts/executions` — declarar intento en ambiente.
- `POST /api/sql-scripts/executions/{id}/events` — agregar transición declarada.
- `POST /api/sql-scripts/executions/{id}/evidence` — agregar evidencia declarativa.
- `GET /api/sql-scripts/environment-status?releaseId=&environmentId=` — estado/pending por inclusión.
- `GET /api/sql-scripts/history?projectId=&repositoryId=&environmentId=&search=` — historial.

Las claves de idempotencia están respaldadas por índices únicos y transacciones. Misma clave y mismo payload retorna el registro previo; payload distinto produce conflicto HTTP 409.

## Lectura y seguridad

El escaneo solo permite repositorios ya inventariados y roots configurados como accesibles. Acepta rutas relativas, valida contención y extensión `.sql`, aplica límite de tamaño, comprueba cada ancestro por reparse points y rechaza symlinks/junctions y rutas UNC. Solo lee bytes para hash; no interpreta ni ejecuta contenido. Un archivo movido, modificado o inaccesible no elimina revisiones anteriores. Las rutas de evidencia nunca se abren. Notas/evidencias rechazan secretos conocidos y contenido que parece cuerpo SQL; las respuestas y errores no incluyen bytes del archivo.

La cancelación se propaga al escaneo. Si un archivo desaparece o falla el acceso durante la lectura, se conserva el catálogo histórico. Las matrices expresan declaraciones y no infieren que una versión esté instalada remotamente.

## Frontend

La sección **SQL Scripts** (`src/frontend/src/features/sql-scripts`) permite seleccionar proyecto y repositorio existentes, registrar scripts, escanear rutas relativas, consultar revisiones, incluir una revisión en release, configurar orden/dependencias, declarar estados por ambiente y consultar evidencia e historial. No ofrece ejecución SQL.

## Persistencia y validación

Migraciones versionadas: `20261119060231_SqlScriptControl`, `20261119060734_SqlScriptIdempotency`, `20261119061018_SqlScriptExecutionSequence` y `20261119065047_SqlScriptAttemptOrdering`. Las pruebas de integración usan SQLite temporal, API HTTP, reinicio del host y fixtures aislados.

Cobertura incluye hashes LF/CRLF/BOM/UTF-16, cambios y desapariciones, rutas autorizadas, traversal, symlink/junction, dependencias cíclicas y orden, revisión exacta, estados y justificaciones, evidencia después del cierre, fechas fuera de orden, idempotencia, triggers append-only, recuperación y proyecciones incompletas. La creación de symlinks puede omitirse si la política de Windows no concede el privilegio al proceso; junctions se prueban separadamente.
