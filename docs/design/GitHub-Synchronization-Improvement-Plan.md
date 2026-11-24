# Plan de mejora: sincronización GitHub

## Propósito y principios

Este plan responde a REL-02A.9: identificar por qué falla cada repositorio sin adivinar, recuperar solo lo necesario y hacer visible el estado de una instalación corporativa grande. Se reutilizan las capas, caché SQLite y adaptador GitHub actuales. No requiere infraestructura externa.

Principios: estado de autenticación separado del resultado de sync; cache nunca se borra por error; estado parcial explícito; errores seguros y acotados; operaciones de datos remotas solo GET; ejecución serial inicial hasta contar con mediciones; todo el trabajo cancelable y consultable localmente.

## Estado actual vs brechas

| Capacidad | Estado actual | Brecha |
|---|---|---|
| GitHub App/secretos | App JWT e installation token en memoria; clave protegida fuera de SQLite; datos consultan `api.github.com` por HTTPS | No cambiar en esta iniciativa; revisar solo compatibilidad al modificar retry/token refresh |
| Paginación | Link-header, límite 20 páginas por endpoint | Sin páginas/cursor persistidos; carga de páginas extra aunque commits/PR se truncan a 100 |
| Cache e idempotencia | Upsert con clave única, guardar por repo, marcar error/items stale, conservar asociaciones | Lookup individual por item; sin historial de intento ni detalle para UI |
| Estado | Connected/Error/etc. y dos timestamps agregados | Estado de conexión confundido con estado de sync; sin PartialSuccess, Cancelled, NotApplicable |
| Reintentos | 3 intentos solo 403/429 de rate-limit, espera acotada | No retry selectivo de 5xx/timeouts/red; sin jitter, cabecera de retry no se conserva completa |
| Selección | Sync toma todos los repos del installation | Sin monitoreo/pausa por repo ni sync dirigido |
| Concurrencia | Secuencial dentro de la ejecución | Sin single-flight; dos POST pueden competir |
| Progreso/cancelación | CT propagado en backend | UI sin progreso y cancelación; sin run identificable después de respuesta |
| Observabilidad | Error público genérico y timestamps simples | Sin operación, status category/code, elapsed, attempts, run history |
| Permisos | No se exponen permisos efectivos | Falta lectura segura de metadatos de permiso para explicar un 403; jamás inferirlos desde ausencia de datos |

## Modelo de ejecución propuesto

Agregar, solo donde necesario:

- `GitHubSyncRun`: installation ID, inicio/fin UTC, tipo `Full`/`Selected`/`Incremental`, estado `Running`/`Succeeded`/`PartialSuccess`/`Failed`/`Cancelled`, totales, items insertados/actualizados, stale, cursor/versión de algoritmo y mensaje resumido.
- `GitHubRepositorySyncResult`: run ID, GitHub repository ID, estado, operación enum, inicio/fin, duración, items, error category, HTTP status numérico opcional, intento final, retry-after/reset UTC, mensaje seguro. Unique por `(RunId, RepositoryId)`.
- `GitHubSyncAttemptEvent` append-only solo si es necesario para reintentos; operación, intento, categoría, HTTP status, elapsed, retry delay y marcas UTC. Nunca URL con nombre/owner, response body, token o headers de autorización.
- Selección por repositorio monitoreado con FK a `GitHubRepository` y propiedad/estado; instalación puede tener repos conocidos no monitoreados. Mantener asociaciones manuales existentes.

No duplicar GitHubRepository/GitHubItem. Conservar `GitHubConnectionState` para Test Access y agregar estado independiente de sync (en nueva proyección/run, no en enum de conexión). Los repos no seleccionados conservan caché y no se llaman stale solo por no estar monitoreados.

## Clasificación y política de recuperación

Evaluar el status junto con endpoint y headers; persistir una categoría controlada: `InvalidCredentials`, `PermissionDenied`, `NotFoundOrNotVisible`, `RateLimited`, `TransientServer`, `Timeout`, `Network`, `Cancelled`, `InvalidRequest`, `EmptyOrNotApplicable`, `Persistence`, `Unexpected`, `PageLimit`.

- 401: renovar una vez token en memoria y repetir una vez; si vuelve a 401, `InvalidCredentials`.
- 403: separar rate limit solo cuando headers/indicador lo respalden; si permiso, no reintentar. No copiar body remoto.
- 404: dato conservador `NotFoundOrNotVisible`; no borrar cache; reconciliar después de confirmación/listado de instalación.
- 409: regla por endpoint; considerar 409 del endpoint de commits en repo vacío como condición válida solo con contrato/test que lo demuestre; mantener demás conflictos como fallo.
- 422: `InvalidRequest`, no retry automático.
- 429 y 403 rate limit: honrar Retry-After/reset real con techo configurable, límite total de espera y cancelación; si ventana excede límite, cerrar run parcial y programar retry manual/futuro.
- 5xx, 408, timeout y red: retries acotados con backoff exponencial y jitter; nunca superar deadline total. Mantener repos stale hasta éxito.
- Cancelación: marcar `Cancelled`, conservar el resultado de repos previos y diferenciar no visitados de fallidos.
- Persistencia: transacción por repo/lote pequeño; rollback solo del lote fallido. Marcar run incomplete sin revertir éxitos confirmados anteriores.

## API y UI propuestas

- `POST /api/github/installations/{id}/sync-runs`: crea run y opcionalmente acepta modo y IDs locales/externos seleccionados, sujeto a autorización existente.
- `GET /api/github/sync-runs/{runId}`: estado, contadores y progreso sin secretos.
- `GET /api/github/sync-runs/{runId}/repositories`: páginas filtrables por estado/categoría/operación; datos sin nombre remoto por defecto o nombre solo en interfaz local autorizada.
- `POST /api/github/sync-runs/{runId}/cancel`: cancela trabajo local; nunca llama GitHub.
- `GET/PUT /api/github/installations/{id}/repositories/monitoring`: lista y cambia selección local. No cambia selección ni permisos en GitHub.
- Conservar endpoint actual temporalmente como wrapper de full sync para compatibilidad, indicando `PartialSuccess` de forma consistente.
- Frontend: resumen de conexión separado de resumen sync; “conectado, último sync parcial”; tabla de repos sincronizados/stale, operación fallida, categoría y hora; contadores/progreso; botón cancelar; filtros; selección “monitoreados”; retry selectivo. No exponer excepción interna ni cuerpo remoto.

## Plan incremental

### INC-REL-02A.10 — Observabilidad y clasificación persistente (prioridad 1)

**Objetivo:** que el siguiente fallo por repo explique qué operación y categoría falló, sin revelar secreto ni respuesta remota.

**Archivos/capas:** Domain `GitHubEntities.cs` para estados/resultados; Application `GitHubContracts.cs`; Infrastructure `GitHubApplicationService.cs`, `GitHubRemoteClient.cs`, `ControlCenterDbContext.cs` y migración; API `GitHubEndpoints.cs`; pruebas `GitHubApiTests.cs`, `GitHubRemoteClientTests.cs`; documentación de operación.

**Dominio:** estados de ejecución y categorías controlados; un resultado por repo/run; historial de ejecución append-only. **API:** mantener sync existente pero devolver resumen parcial explícito, opcional endpoint para consultar run. **SQLite:** tablas/índices/FKs para run y resultado. **React:** mínimo mensaje “completo/parcial” y tabla de fallos; progreso detallado puede esperar.

**Pruebas:** 401/403 rate/permisos/404/409/422/429/500, timeout, network, cancellation, error DB; comprobar que mensaje/body/token no persiste; un fallo por repo conserva éxitos y cache vieja; `LastSuccessfulSyncAtUtc` no avanza en parcial.

**Riesgos:** crecimiento de historial; proteger datos identificadores; migración con tabla grande. Retención local configurable después, no borrar historial inicialmente.

**Aceptación:** cada repositorio fallido identifica operación, categoría y hora; status HTTP y duración cuando existan; `PartialSuccess` inequívoco; connection state conserva el resultado de Test Access; no secret/body; tests con SQLite temporal.

**Dependencias:** ninguna.

### INC-REL-02A.11 — Retry/recovery selectivos y single-flight (prioridad 2)

**Objetivo:** permitir reintentar stale sin otro recorrido masivo y prevenir sync concurrente para la misma instalación.

**Archivos/capas:** Application contratos/casos de uso; Infrastructure `GitHubApplicationService`, política HTTP/remota y persistence; API para iniciar/reintentar/consultar/cancelar run; React GitHub; pruebas de servicio, API y HTTP simulado.

**Dominio:** target de sync por instalación/repositorio y estados Cancelled/Partial. **API:** start run con selection, get progress, cancel, retry fallidos. **SQLite:** run/result append-only e índice de estado. **UI:** progreso y acciones de retry/cancel.

**Pruebas:** single-flight por instalación; otra instalación puede correr separada sujeto a rate; cancellation; Retry-After largo y corto; 5xx/timeouts, token refresh de una vez; error local; reintento solo fallidos; datos exitosos y asociaciones preservadas.

**Riesgos:** token compartido en fábrica (race de renovación); progreso y cancellation deben ser seguros al cerrar host; espera no debe bloquear thread.

**Aceptación:** una ejecución activa por instalación; cancelación local observable; reintento no vuelve a consultar repositorios sanos si el usuario selecciona solo fallidos; estado stale se resuelve solo tras éxito.

**Dependencias:** A.10.

### INC-REL-02A.12 — Selección monitoreada y costo controlado (prioridad 3)

**Objetivo:** permitir definir qué repositorios DCC mantiene al día y evitar que Test Access implique sincronización de todos.

**Archivos/capas:** Domain repositorio/selección; Application contracts; Infrastructure cache/query; API; módulo React GitHub; migración SQLite; pruebas.

**Dominio:** selección local con estado monitoreado/pausado; repositorio externo mantiene identidad actual. **API:** listar/guardar selección y sync seleccionado. **SQLite:** FK/index por InstallationId/monitoring. **UI:** paginación/filtros, selección por página/criterio y total seleccionado; advertencia clara antes de Full sync.

**Pruebas:** cientos/miles de repositorios sintéticos, filtros/paginación SQL, selección no borra caché, selección no cambia permisos remotos, sync seleccionado exacto, repositorio nuevo al reconcile.

**Riesgos:** selección corporativa amplia; configuración accidental; repos compartidos entre instalaciones. No cambiar instalación remota.

**Aceptación:** usuario puede elegir subconjunto persistente; endpoint recibe selección validada; ninguna ruta predeterminada inicia sync masivo inadvertido; conteo/alcance se confirma antes de comenzar.

**Dependencias:** A.10 y A.11.

### INC-REL-02A.13 — Paginación/escala y persistencia eficiente (prioridad 4)

**Objetivo:** medir y reducir requests y consultas SQLite manteniendo reconciliación completa periódica.

**Archivos/capas:** `GitHubRemoteClient.cs`, `GitHubApplicationService.cs`, SQLite mappings/index/migrations si evidencia lo requiere, dashboard UI y suite de rendimiento reproducible.

**Dominio:** cursor/fecha por operación si la API permite incremental confiable; registrar watermarks y tipo Full/Incremental. **API:** métricas de páginas/items/duración. **SQLite:** bulk/preloaded key upsert por lote, transacción por repositorio, índices con plan comprobado. **React:** frescura por conjunto, última full y delta.

**Pruebas:** paginación >100 y límite de 20 explícito; delta + reconciliación; repositorios grandes; 276 y 1,000 sintéticos; cantidad de llamadas, duración, memoria y crecimiento SQLite medidos; errores a mitad de página sin pérdida.

**Riesgos:** endpoints GitHub ofrecen distintos filtros; una estrategia incremental incompleta puede omitir estados o borrados. Mantener full reconcile hasta probar equivalencia.

**Aceptación:** mediciones comparables reproducibles, sin datos borrados por omisión, presupuesto configurable; commit/PR truncation eliminada o declarada; reduce consultas SQLite N+1; tasa de error no empeora.

**Dependencias:** A.10–A.12.

### INC-REL-02A.14 — Permisos efectivos y certificación operativa (prioridad 5)

**Objetivo:** distinguir acceso/configuración de App por permiso real y documentar alcance de instalación.

**Archivos/capas:** remote client para lectura de metadatos oficial con validación de host; contratos/API/UI; pruebas simuladas; guía de operación/certificación.

**Dominio:** snapshot mínimo de permisos declarados por instalación y hora observado; no guardar token ni respuesta íntegra. **API:** endpoint local de diagnósticos seguros. **SQLite:** solo si el historial de permisos se necesita; preferir snapshot actual agregado y no duplicar secretos. **UI:** permiso requerido/read present/unknown y acceso a repos seleccionados; Unknown se mantiene desconocido.

**Pruebas:** permiso presente/ausente/no disponible; scopes solo lectura; respuesta no guarda body ni token; URL HTTPS host estricta; no cambia permisos ni instala repos.

**Riesgos:** permisos publicados de App y permiso efectivo de instalación pueden diferir; mostrar la fuente y hora, no inferir acceso desde repositorios visibles.

**Aceptación:** cada endpoint requerido se mapea a permiso read; valores provienen de endpoint/documentación oficial; desconocido visible; cero escrituras remotas.

**Dependencias:** A.10; certificación real posterior con App autorizada, sin cambios automáticos.

## Validación transversal y orden recomendado

Cada incremento conserva `dotnet build -c Release`, suite .NET, React build/lint, EF model check, `git diff --check`, migraciones sobre SQLite temporal y tests HTTP simulados. Una prueba real corporativa se limita a repositorios seleccionados y se ejecuta solo con autorización expresa. Antes de cualquier sync que afecte caché Personal se debe comunicar cuántos repositorios se consultarán.

Orden recomendado: A.10 (observabilidad) → A.11 (resiliencia) → A.12 (selección) → A.13 (rendimiento/incremental) → A.14 (permiso efectivo). La selección podría adelantarse antes de nuevos sync de gran volumen una vez instrumentada la selección y medición necesarias; no correr otro full sync como diagnóstico.

## Criterio general de cierre

No declarar escalabilidad certificada solo porque una llamada responde HTTP 200. Se requiere ejecución sin stale inexplicado en un alcance acordado, resultados por repo auditables, rate-limit/resiliencia verificables con simulación y mediciones reproducibles de requests/latencia/memoria/SQLite. Los datos ausentes, permisos no inspeccionables y repositorios no monitoreados deben mostrarse como desconocidos o fuera de alcance, no como éxito.
