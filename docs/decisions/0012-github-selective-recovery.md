# ADR-0012: Recuperación selectiva y estado independiente de sincronización GitHub

- **Estado:** Aceptado para REL-02A.11
- **Fecha:** 2026-11-24

## Contexto

REL-02A.10 ya persiste la ejecución, resultados agregados por repositorio/operación y errores seguros. La sincronización global podía dejar repositorios stale, pero no había forma de recuperar únicamente esos repositorios, ni una barrera persistente contra ejecuciones simultáneas por instalación.

## Decisiones

- Se conservan `GitHubConnectionState` para autenticación/conectividad verificada y `GitHubSyncRunState` para el resultado de sync. Un error de repositorio no degrada una conexión cuyo listado autorizado se consultó correctamente; errores explícitos de autenticación/permisos sí actualizan el estado correspondiente.
- `GitHubSyncRunMode` registra `Full`, `SelectedRepositories` o `StaleRepositories`. Cada ejecución selectiva persiste el snapshot de IDs externos objetivo; duplicados de entrada se normalizan, y todo ID debe pertenecer a la instalación local.
- La recuperación valida credenciales/acceso consultando el listado autorizado de instalación y solo descarga actividad para los objetivos. La lista compartida puede incluir paginación de repositorios; otros 268 repositorios no reciben consultas de ramas/commits/PR/checks durante el retry selectivo.
- El estado stale se limpia solo cuando la recuperación completa del repositorio es exitosa. Fallos conservan items, asociaciones, último éxito por repositorio y diagnóstico anterior. Un retry exitoso no avanza la fecha de éxito global ni cambia el resultado del run global.
- `LastSuccessfulSyncAtUtc` se agrega a `GitHubRepository`; `GitHubRepository.SyncedAtUtc` sigue describiendo actualización de catálogo. La última fecha/estado global y selective se proyectan desde `GitHubSyncRun`; no se duplican contadores de historial en instalación.
- Un índice SQLite único filtrado por instalación con `State=Running` es el mecanismo de single-flight. Resuelve carreras a nivel de persistencia, no solo por un semaphore de proceso. Una segunda petición recibe HTTP 409.
- En arranque, runs que quedaron `Running` se marcan `Interrupted`, se sella su fin y se marca stale solo el ámbito de la ejecución. La migración reconcilia también ejecuciones antiguas `Running` antes de crear el índice, manteniendo segura la instalación de bases previas.
- Los límites activos `RateLimitResetAtUtc` bloquean retries selectivos antes de llamadas HTTP con HTTP 429 y fecha de reset. No se agrega política automática de retries; se conservan las políticas acotadas existentes.
- El retry stale acepta hasta 300 repositorios; más requiere selección explícita. No existe monitoreo persistente/pausa por repositorio en este incremento.

## Persistencia y reversión

La migración `GitHubSelectiveRecovery` es aditiva: agrega modo y alcance al run, último éxito por repositorio y un índice de exclusión. Migra esquemas 14 y 15 a 16 en staging seguro. No elimina caché ni historial. Un binario anterior rechazará el esquema nuevo; la reversión debe seguir el respaldo SQLite validado descrito por STAB y restauración manual controlada. No se intenta downgrade automático.

## Consecuencias y límites

- El endpoint selectivo es síncrono y espera a que termine; mientras corre, status permite detectar la ejecución y los demás inicios devuelven 409. No hay streaming, cancelación por endpoint ni paralelismo entre repositorios.
- La consulta de repositorios autorizados es una validación compartida y no una sincronización de actividad de todos los repositorios.
- No se realiza ninguna escritura remota GitHub. GitHub real y SQLite Personal quedan fuera de esta fase.
- La cobertura automatizada debe demostrar éxito completo, éxito parcial, todos fallidos, deduplicación, aislamiento de instalación, rate limit, concurrencia, reinicio y conservación de caché.
