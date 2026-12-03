# Plan de mejora: sincronización GitHub

## Propósito y principios

Este plan responde a REL-02A.9: identificar por qué falla cada repositorio sin adivinar, recuperar solo lo necesario y hacer visible el estado de una instalación corporativa grande. Se reutilizan las capas, caché SQLite y adaptador GitHub actuales. No requiere infraestructura externa.

Principios: estado de autenticación separado del resultado de sync; cache nunca se borra por error; estado parcial explícito; errores seguros y acotados; operaciones de datos remotas solo GET; concurrencia limitada por repositorio y por HTTP; todo el trabajo cancelable y consultable localmente.

## Estado actual vs brechas

| Capacidad | Estado actual | Brecha |
|---|---|---|
| GitHub App/secretos | App JWT e installation token en memoria; clave protegida fuera de SQLite; datos consultan `api.github.com` por HTTPS | No cambiar en esta iniciativa; revisar solo compatibilidad al modificar retry/token refresh |
| Paginación | Link-header, límite 20 páginas por endpoint | Sin páginas/cursor persistidos; carga de páginas extra aunque commits/PR se truncan a 100 |
| Cache e idempotencia | Upsert con clave única, guardar por repo, marcar error/items stale, conservar asociaciones; éxito por repositorio separado | Lookup individual por item; optimización del N+1 pendiente |
| Estado | `GitHubConnectionState` separado de `GitHubSyncRunState`; estado global y selective derivado del historial | `NotApplicable` no se usa; optimización futura según selección monitoreada |
| Reintentos | Hasta 3 intentos totales para rate-limit, red, timeout, 408 y 5xx; jitter transitorio; pausa compartida por instalación | Falta coordinar por `X-RateLimit-Resource`; ampliar evidencia de `Retry-After` con pruebas de cancelación durante pausa larga |
| Selección | Preferencia local persistente por repositorio; catálogo paginado; sync por selección, monitoreados o proyecto | Historial de ejecuciones ya grandes y concurrencia serial; A.13 medirá/optimizará el costo |
| Concurrencia | Hasta 3 repositorios concurrentes (configurable 1–5), gate HTTP global 8 (1–20), dos workers de instalación; pipeline con canal acotado y escritor SQLite único por run | Gate HTTP validado con handler simulado; falta benchmark con persistencia end-to-end en cada nivel |
| Progreso/cancelación | Endpoints 202 + polling de job, run/persistencia por repositorio y cancelación local; cancellation token marca `Cancelled`; al reiniciar, run abierto pasa a `Interrupted` | Cola queued y estado preliminar viven en memoria; falta progreso durable de repo actual/operación/pausa y cancelación seccionada en todas las ventanas |
| Observabilidad | Ejecuciones por modo, resultado parcial/total, fechas globales y por repo, stale y diagnóstico de A.10 | Retención y optimización del N+1 pendientes |
| Permisos | No se exponen permisos efectivos | Falta lectura segura de metadatos de permiso para explicar un 403; jamás inferirlos desde ausencia de datos |

### Estado de REL-02A.13

Implementados: jobs HTTP 202 para los flujos usados por React; cola local acotada; scopes independientes por job; concurrencia configurable de lectura por repositorio; canal con capacidad acotada y persistencia secuencial; límite global HTTP configurable; gate de renovación de token por instalación; pausas conservadoras por rate-limit; retries transitorios con máximo de tres intentos; vista y cancelación del job.

Pendiente: persistir la cola antes de aceptar para sobrevivir una caída en estado `Queued`; retirar/transformar los endpoints síncronos restantes; contadores durables de repositorio en proceso, operaciones y motivo de rate limit; particionar la coordinación por recurso; medir end-to-end de SQLite en benchmark 276 a concurrencias 1/2/3/5; certificar cancelación durante rate limit secundario largo y cierre abrupto del launcher.

Mediciones sintéticas de lectura remota (tres repeticiones de 276 repositorios, 8 ms latencia simulada): medianas de 3541/2232/1496/914 ms para concurrencia 1/2/3/5. No son rendimiento real de GitHub ni end-to-end de SQLite. Detalle en `docs/verification/REL-02A.13-github-sync-optimization.md`.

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

**Archivos/capas:** Application contratos/casos de uso; Infrastructure `GitHubApplicationService`, persistencia y migración; API para full/selective/stale retry y status; React GitHub; pruebas de servicio, API y HTTP simulado.

**Dominio:** modos de ejecución y snapshot de IDs objetivo; estados `Cancelled`/`Interrupted`/`PartialSuccess`; fecha de último éxito por repositorio. **API:** start sync y recovery con selección validada; consultar estado/progreso y diagnósticos existentes. **SQLite:** run/result, índice parcial único de ejecución activa. **UI:** estado separado conexión/sync y acciones confirmadas de retry individual, selección y stale. La cancelación usa el `CancellationToken` de la petición; no hay endpoint cancel independiente.

**Pruebas:** single-flight y 409 por instalación; cancelación HTTP; reinicio y `Interrupted`; recuperación exitosa/parcial/fallida; rate limit activo antes de enviar requests; 276 repositorios y ocho stale con reintento solo de objetivos; IDs duplicados y cruzados; fechas globales/por repo; migración desde 14/15. El retry HTTP y token refresh no cambian en este incremento.

**Riesgos:** el endpoint espera sin stream de progreso; el cierre cancela el request si el host se detiene; las políticas de retry automáticas permanecen las de A.10.

**Aceptación:** una ejecución activa por instalación; recuperación limitada a objetivos tras validación compartida de acceso; no avanza éxito global; estado stale se resuelve solo tras éxito; caché e historial previo conservados.

**Dependencias:** A.10.

**Estado de implementación REL-02A.11:** implementado en la rama de certificación. Se agregaron `Full`, `SelectedRepositories` y `StaleRepositories`; `Interrupted`; snapshot de IDs objetivo; `LastSuccessfulSyncAtUtc` por repositorio; estado API independiente; reintento individual/selección/stale; límite de 300 IDs y deduplicación; validación de instalación; preflight HTTP 429 ante reset futuro; e índice único filtrado que permite un solo `Running` por instalación. La migración reconcilia runs previos `Running` como `Interrupted` y marca stale únicamente su ámbito. Los resultados globales y sus fechas no avanzan durante la recuperación selectiva.

La recuperación consulta una vez el listado autorizado de instalación para validar autenticación/pertenencia y después ejecuta operaciones de actividad solo para los objetivos seleccionados. No hay retry HTTP nuevo ni ejecución paralela. El retry de stale sobre más de 300 repositorios se rechaza para requerir selección explícita.

**Verificación requerida:** integración HTTP simulada con SQLite temporal; escenarios 276/8, recuperación selectiva, parcial y fallida, cross-installation, duplicados, rate limit, concurrencia, reinicio e integridad desde los esquemas de 14 y 15 migraciones. Consultar `docs/verification/REL-02A.11-github-selective-recovery.md` para evidencia final.

### INC-REL-02A.12 — Selección monitoreada y costo controlado (prioridad 3)

**Objetivo:** permitir definir qué repositorios DCC mantiene al día y evitar que Test Access implique sincronización de todos.

**Archivos/capas:** Domain repositorio/selección; Application contracts; Infrastructure cache/query; API; módulo React GitHub; migración SQLite; pruebas.

**Dominio:** selección local con estado monitoreado/pausado; repositorio externo mantiene identidad actual. **API:** listar/guardar selección y sync seleccionado. **SQLite:** FK/index por InstallationId/monitoring. **UI:** paginación/filtros, selección por página/criterio y total seleccionado; advertencia clara antes de Full sync.

**Pruebas:** cientos/miles de repositorios sintéticos, filtros/paginación SQL, selección no borra caché, selección no cambia permisos remotos, sync seleccionado exacto, repositorio nuevo al reconcile.

**Riesgos:** selección corporativa amplia; configuración accidental; repos compartidos entre instalaciones. No cambiar instalación remota.

**Aceptación:** usuario puede elegir subconjunto persistente; endpoint recibe selección validada; ninguna ruta predeterminada inicia sync masivo inadvertido; conteo/alcance se confirma antes de comenzar.

**Dependencias:** A.10 y A.11.

**Estado de implementación REL-02A.12:** implementado localmente en la rama de certificación. `GitHubRepository.IsMonitored` se agrega como preferencia local predeterminada `false`; `IsAvailableInInstallation` separa descubrimiento/autorización de retención histórica. `Discovery` consulta el listado de instalación, actualiza metadatos y reconcilia ausencias como no disponibles, pero no pide actividad ni avanza el éxito global. Los repositorios nuevos no heredan el monitoreo. Los datos, links e items existentes permanecen almacenados.

El catálogo (`GET /repository-catalog`) filtra y pagina en SQLite (máximo 100 por página) y agrega conteos. La UI permite filtros, selección por página, monitorear/pausar, sync de monitoreados, selección explícita, sync por proyecto (repositorios del proyecto y sus componentes) y un full sync con confirmación. Los alcances dirigidos tienen límite de 300. Test Access solo valida acceso y no altera el catálogo. Pausar monitoreo no elimina asociaciones ni caché. Discovery solo marca como no disponibles al completar correctamente el listado; un error o interrupción conserva el estado anterior.

**API implementada:** `POST /installations/{id}/discover`, `GET /installations/{id}/repository-catalog`, `PUT /installations/{id}/repositories/monitoring` (bulk y por ID), `POST /installations/{id}/sync-monitored`, `POST /installations/{id}/sync-selected`, `POST /installations/{id}/projects/{projectId}/sync`, lectura de repositorios locales del proyecto y vínculo GitHub/local limitado a instalación. No se envían escrituras a GitHub.

**Validación:** prueba HTTP simulada a escala y persistencia SQLite temporal; la evidencia final vive en `docs/verification/REL-02A.12-github-repository-monitoring.md`. No incluye certificación de GitHub real ni de la base Personal.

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

## Addendum REL-02A.13.1 — estado de durabilidad

| Capacidad | Estado actualizado | Evidencia / brecha |
|---|---|---|
| Admisión durable antes de 202 | Implementada | `GitHubSyncJob` se guarda antes de responder; prueba HTTP/SQLite focal pasó 1/1. |
| Idempotencia y unicidad por instalación | Implementada | Hash de alcance y restricciones únicas; repetición misma carga y conflicto de carga distinta ejercitados en la prueba focal. |
| Reconciliación tras reinicio | Implementada, parcialmente probada | Job Queued sintético se recupera como Interrupted sin ejecutar remoto. Falta cierre abrupto con proceso hijo en todas las ventanas. |
| Rutas modernas y heredadas | Enrutadas al pipeline durable | Rutas legadas esperan el mismo job; revisión de código hecha, prueba consolidada no completada. |
| Progreso | Persistido por job/run a granularidad de repositorio | Campos de contadores, operación y reset disponibles; falta ejecución completa de los escenarios de progreso tras reinicio. |
| Cancelación | Implementación presente | `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache` pasó 1/1; ventanas críticas de credenciales, semáforo, body, paginación, backoff/rate limit, persistencia y shutdown aún no certificadas. |
| Benchmark 276/8 a concurrencia 1/2/3/5 | Prueba end-to-end agregada | Tres bases temporales por nivel, API 202 a terminal SQLite e integridad independiente; corrida excedió timeout, métricas no disponibles. Los tiempos remotos de A.13 son históricos y no sustituyen este resultado. |
| Esquema | 19 migraciones versionadas | Migración/backup desde 14, 16 y 17 pasó 4/4 en SQLite temporal; no aplicadas a Personal. La suite global aún requiere completarse. |

Dictamen de la estabilización A.13.1: **PARCIAL** hasta completar suite .NET, benchmark y cierres/cancelaciones pendientes. No iniciar A.14 ni REL-02B con base en este addendum.

### Addendum REL-02A.13.2 — evidencia Windows y brechas restantes (2026-11-25)

La ejecución manual certificada desde PowerShell normal produjo cuatro TRX completos: 41 Unit, 3 Launcher, 125 Integration excluyendo benchmark y 1 benchmark durable independiente (170/170; cero fallo/aborto/omitida; código de salida 0). El benchmark de 276 repositorios y ocho fallos simulados midió concurrencia de repositorios 1/2/3/5 con tres repeticiones; medianas 51,750/54,636/48,139/50,265 ms y picos de working set 231,333,888/248,258,560/263,208,960/270,327,808 bytes. Cada repetición hizo 277 solicitudes simuladas y persistió 276 repositorios/804 elementos. Se conserva concurrencia por defecto 3. Estas mediciones no caracterizan GitHub real ni solicitudes HTTP simultáneas; no midieron p50/p95, retries, cola/procesamiento separado o tamaño SQLite.

La ejecución acumulada aprobó fixtures/migración desde 14/16/17, backup WAL, integridad/FK, rechazo de esquema futuro y puntos de crash del **host de migraciones**. No existe evidencia equivalente de crash del worker GitHub: las ventanas A–F (persistido/pre-enqueue, enqueued/pre-worker, Running, transacción de sync, resultados/pre-terminal y cancelación pendiente) siguen NO VERIFICADAS. De las trece ventanas de cancelación, solo existe evidencia parcial para cancelación selectiva cooperativa y propagación de tokens; no están certificadas barreras deterministas para todos los puntos enumerados en el informe A.13.2.

Por tanto el plan técnico de durabilidad/cancelación no se considera cerrado. Siguiente paso recomendado: diseñar harness de proceso hijo Testing-only con señalización determinista y SQLite aislada; añadir fallos abruptos A–F; parametrizar barreras de cancelación e inyectar `TimeProvider`/señales sin esperas arbitrarias; ejecutar cada caso focal y después suite acumulada. Mantener el resultado **PARCIAL** hasta contar con esos resultados nuevos. Ver [informe de certificación A.13.2](../verification/REL-02A.13.2-github-final-certification.md).

## Addendum REL-02A.13.2 — diagnóstico de certificación

| Área | Resultado A.13.2 | Acción pendiente |
|---|---|---|
| Testhost UnitTests | VSTest recibió WinSock 10013 en comunicación local antes de ejecutar tests; TRX total 0. | Repetir suites en PowerShell normal y conservar TRX/diagnóstico. |
| IntegrationTests/Launcher | Pruebas focales de durabilidad y launcher pasaron 1/1 cada una; IntegrationTests completa no obtuvo resultado terminal. | Ejecutar cada proyecto completo por separado. |
| Benchmark 276/8 | La prueba estuvo activa más de 10 min sin métricas; no hay error SQLite/assertion registrado. | Repetir separado en entorno estable; capturar TRX y recursos del proceso. |
| `--blame-hang` | En este entorno el data collector no conectó tras 90 s antes del benchmark. | Usar blame solo en una sesión donde la inicialización del collector funcione; no aumentar timeout de forma global. |
| Cancelación/crash | Matriz de 13 ventanas y proceso hijo A–F sin certificación completa. | Añadir/señalizar pruebas deterministas en la rama solo si una ejecución normal permite validarlas; no sustituir con evidencia STAB de SQLite. |
| Migración | Evidencia focal histórica A.13.1 4/4 desde 14/16/17; no repetida en A.13.2. | Confirmar desde PowerShell normal el salto acumulado y rechazo de esquema más nuevo. |

El bloqueo documentado antes de REL-02A.13.2C era de certificación, no una autorización para ampliar funcionalidad. El addendum final registra la regresión acumulada completada.

### Addendum REL-02A.13.2C — certificación acumulada completada

El candidato `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab` pasó Build Release, UnitTests (41/41), Launcher.Tests (4/4), IntegrationTests (143/143, excluyendo únicamente el benchmark durable) y benchmark separado (1/1). El benchmark verificó 276 repositorios, 8 fallos simulados, 804 items, 277 requests por repetición y persistencia terminal/integridad SQLite para concurrencias 1, 2, 3 y 5. La suite acumulada contiene CRASH-01..06, CANCEL-01..13 y los escenarios de migración/WAL. Ver `docs/verification/REL-02A.13.2C-github-final-regression.md`.

Las medianas actuales son 63.446, 65.777, 75.505 y 69.496 ms, 22,6 %, 20,4 %, 56,8 % y 38,3 % mayores que las medianas históricas. Las métricas funcionales, solicitudes, concurrencia efectiva, conteos e integridad satisfacen las aserciones. No se obtuvo perfil CPU/disco ni hay umbral temporal aprobado, por lo que el aumento se registra como riesgo observado, sin atribuir causa ni cambiar el valor predeterminado 3. No se realizan optimizaciones en este cierre.

**Estado REL-02A.13.2C: COMPLETO** para certificación local simulada; no cubre GitHub real, permisos efectivos ni UI visual.

### Addendum REL-02A.14D — evidencia real corporativa y brechas restantes (2026-11-27)

La instalación Personal 0.1.4 autenticó y descubrió 278 repositorios (3 páginas), reintentó selectivamente ocho stale (8/8 recuperados) y sincronizó repetidamente los cinco repositorios que el usuario marcó como monitorizados. Dos runs controlados procesaron 80 items cada uno con 86 requests, 32 diagnósticos y concurrencia observada máxima 3; una tercera ejecución Monitored exitosa aparece en el historial antes del reinicio. La otra instalación GitHub configurada conservó su cache/fingerprints. El usuario confirmó la vista GitHub con ejecuciones exitosas y stale=0, además del Dashboard.

Hallazgos que requieren seguimiento antes de cerrar la certificación corporativa:

1. **Contabilidad de Discovery:** el resumen del run persiste cero requests pese a que el detalle de operación registra tres GET paginados HTTP 200. Priorizar corrección y prueba del agregado, con ejecución focal y no global.
2. **Completitud de actividad real:** el endpoint de Commit Status respondió 200, pero devolvió cero entradas. Registrar la categoría como no demostrada con datos; no fabricar actividad remota.
3. **Permisos efectivos:** el acceso privado prueba que la instalación puede leer esos recursos, no que todos los permisos efectivos sean mínimos. Verificar un snapshot de solo lectura de permisos sin cambiar configuración.
4. **Observabilidad/UI:** las métricas de memoria no capturaron una serie suficiente para medir el pico; la UI no se recorrió exhaustivamente para filtros, progreso, errores y selección individual.
5. **Validación final Personal:** el API recuperó estado tras reinicio y no había job activo; la inspección SQLite tras el cierre final quedó limitada porque el proceso de herramientas resuelve LocalAppData a un AppContainer distinto. No eludir esta separación.

Resultado: **PARCIAL**. Discovery no avanzó la fecha global; no se sincronizó toda la organización. Ocho HTTP 409 fueron clasificados como `NotApplicable / EmptyRepository`; la causa original de stale sigue desconocida. Ver `docs/verification/REL-02A.14D-github-corporate-final-certification.md`.

### Addendum REL-02A.13.2A — pruebas de crash de worker

Se añadió un hook de barrera disponible solo en Testing, con implementación no-op por defecto y reemplazo en IntegrationTests. Production no registra ni resuelve el hook. El harness de proceso hijo termina realmente el árbol iniciado por cada prueba y reinicia sobre SQLite temporal. CRASH-01..06 pasan 6/6, incluyendo interrupción con transacción SQLite abierta, recuperación del run persistido, no reanudación remota, preservación de contenido/fecha y ausencia de jobs activos huérfanos. La regresión acumulada en el runner volvió a tener handshake timeout de 90 s en los tres test projects (TRX total 0), por lo que su estado queda NO VERIFICADO. No repetir el benchmark durable. La matriz completa de 13 cancelaciones continúa pendiente para A.13.2B. Dictamen: **PARCIAL** hasta verificar suite acumulada en un runner que complete VSTest; no mezclar ese bloqueo con el resultado focal 6/6.

### Seguimiento REL-02A.14D.5 — evidencia real en 0.1.6

GH-DEF-01 quedó verificado con un único Discovery corporativo: 280 repositorios en 14,453 s, con cuatro solicitudes en Job, Run y detalle. Una correspondió a la emisión del token de instalación y tres al GET paginado. No hubo reintentos, errores ni descarga de actividad. Se mantuvo la fecha global exitosa y se observó el catálogo de la segunda instalación estable.

El usuario aceptó la limitación de Commit Status en el alcance autorizado. El rendimiento medido abarca Discovery y los runs selectivos y de recuperación anteriores. La comparación global equivalente queda sin realizar.

REL-02A.14D.5A cerró GH-VAL-03 con la confirmación del usuario sobre los permisos efectivos de solo lectura. El acceso autorizado **All repositories** cubre repositorios actuales y futuros. La selección de cinco repositorios monitorizados delimita el modo Monitored. La certificación corporativa queda **completa para uso Personal, con limitaciones documentadas**. Ver [validación final](../verification/REL-02A.14D.5-github-final-closure.md).
