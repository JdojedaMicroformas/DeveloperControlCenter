# ADR-0011: Diagnósticos agregados de sincronización GitHub

- **Estado:** Aceptado para REL-02A.10
- **Fecha:** 2026-11-24

## Contexto

Los recorridos corporativos previos detectaron repositorios stale, pero persistían solo mensajes genéricos. La siguiente ejecución necesita identificar la operación y evidencia HTTP segura sin guardar un registro SQLite por cada respuesta exitosa ni copiar cuerpos remotos.

## Decisión

- Cada sync crea un `GitHubSyncRun` con ID/correlation ID, instalación, inicio/fin, duración, estado, contadores y total exacto de intentos HTTP.
- Los intentos se agregan en memoria por ejecución, repositorio y operación. Al cerrar cada repositorio se persiste un único `GitHubSyncOperationResult` por grupo; incluye número de requests/retries, duración acumulada, resultado, status HTTP, request ID de GitHub, rate limit disponible y error categorizado.
- Se persisten fallos y sus campos explícitos permitidos; respuestas exitosas se agregan sin filas por intento. No se persisten URLs remotas, bodies, Authorization/cookies, JWT, installation tokens o PEM.
- `GitHubConnectionState` sigue describiendo la conexión; `GitHubSyncRunState` describe la ejecución e incluye `PartialSuccess`/`Cancelled`.
- El índice `(RunId, GitHubRepositoryId, Operation)` evita registros duplicados por grupo. Al borrar una instalación, la FK elimina su historial local asociado.
- La consulta de resultados es paginada; la caché de repositorios/items sigue en el modelo existente y se conserva ante fallas parciales.
- HTTP 409 solo se reconoce como `EmptyRepository` para la operación de commits y cuando el body temporal de respuesta incluye la frase esperada; el body se descarta y no se persiste. Sin evidencia contextual, la categoría es `Unknown`.

## Consecuencias

El historial consume aproximadamente una fila por operación lógica y repositorio por ejecución, más la ejecución, en lugar de una fila por cada página/attempt exitoso. El endpoint mantiene sync actual y añade lecturas locales del historial. No se cambian concurrencia ni política automática de reintentos. En un fallo físico de SQLite puede quedar una ejecución incompleta si tampoco es posible guardar el registro secundario de `PersistenceError`; el sistema no finge que se persistió ese diagnóstico.

## Seguridad y operación

Los campos de respuesta se redactan por lista permitida. El request ID y headers rate-limit son metadatos de diagnóstico, no autenticación. El mensaje se limita y sanitiza. Las pruebas usan handlers simulados y SQLite temporal; no se conecta a GitHub real ni a SQLite Personal.

## Revisión futura

Antes de retención/limpieza futura, medir crecimiento de filas con syncs sintéticos. No se borra historial automáticamente en REL-02A.10.
