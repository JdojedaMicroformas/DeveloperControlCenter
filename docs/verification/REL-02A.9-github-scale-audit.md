# REL-02A.9 — Auditoría de sincronización GitHub a escala corporativa

- **Dictamen:** PARCIAL (causa de los ocho repositorios stale no identificable con la evidencia persistida)
- **Fecha:** 2026-11-24
- **Rama de trabajo:** `feature/REL-02-integrations-certification`
- **HEAD auditado:** `644acea230838b4f7eee0519d3f08516e414be50`
- **Alcance:** inspección de código y evidencia REL-02A.8 existente; no se ejecutó otra sincronización, no se consultó directamente la base Personal y no se detuvo DCC.

## Resumen

El cliente procesó las instalaciones y repositorios de manera secuencial. Los dos syncs corporativos reales devolvieron HTTP 200, pero ambos fueron parciales: el segundo registró 276 repositorios, 5,409 elementos y 8 stale; la instalación quedó `Error` y no tenía `LastSuccessfulSyncAtUtc`. La caché y la integridad SQLite fueron verificadas en REL-02A.8.

No existe evidencia local conservada que vincule cada stale a una operación, código HTTP, excepción concreta, duración, intento ni cabeceras de rate limit. Por tanto, **no se confirma una causa raíz para esos ocho repositorios**. Errores de permisos/acceso, recurso ausente, límite, servicio remoto y fallos de respuesta son posibilidades del código, no causas demostradas del incidente.

El endpoint de sync cubre toda la instalación, serialmente, sin selección de repositorios ni progreso consultable. Paginación está acotada a veinte páginas por consulta. El cliente realiza solicitudes por repositorio para ramas, commits, PR, reviews, checks/statuses y Actions. El costo estimado escala linealmente con el número de repositorios más los PR y hasta 30 commits inspeccionados para checks.

## Evidencia observada y sus límites

Las mediciones siguientes provienen del informe REL-02A.8 y de sus snapshots SQLite con SQLite Online Backup API; no se volvieron a leer o escribir las bases durante esta auditoría.

| Medición real | Ejecución 1 | Ejecución 2 |
|---|---:|---:|
| HTTP del endpoint local de sync | 200 | 200 |
| Repositorios reportados | 275 | 276 |
| Elementos procesados | 5,403 | 5,409 |
| Duración de extremo a extremo | 1,720.8 s (28m 40.8s) | 1,566.6 s (26m 06.6s) |
| Resultado | Parcial / `IsStale=true` | Parcial / `IsStale=true` |

Snapshot final reportado: 276 repositorios corporativos, 5,409 elementos, 8 repositorios con error/stale, estado de instalación `Error`, `LastSuccessfulSyncAtUtc` nulo, cero claves de elemento duplicadas, `integrity_check=ok`, cero filas en `foreign_key_check` y 14 migraciones. Tras reiniciar DCC, la caché volvió a estar disponible con esos conteos y condiciones. Memoria observada después del sync: working set de 190.8 MB; **no fue una medición de pico**. El informe previo indica que no se capturaron el número exacto de páginas ni el rate limit restante.

Los conteos cambiaron entre ejecuciones (+1 repositorio y +6 elementos agregados: cinco ramas y un commit según el informe). Eso muestra que el conjunto observado cambió; no demuestra por qué ni en qué instante cambió. No se detectaron duplicados bajo la clave única `(GitHubRepositoryId, Kind, ExternalKey)`.

### Datos disponibles para los stale

| Dato | Disponible en evidencia persistida |
|---|---|
| Número total stale | Sí: 8 |
| Error público genérico | Sí: error genérico de acceso/red por repositorio |
| Identidad de operación que falló | No |
| Código HTTP por repositorio | No |
| Tipo/clase de excepción | No |
| Duración por operación/repositorio | No |
| Número de intentos/reintentos | No |
| Marca de último éxito por repositorio útil para diagnóstico | No se registró en el informe; la marca de repositorio representa sync exitoso, pero no historial de intentos |
| Rate limit restante, `Retry-After` y reset observados por intento | No |
| Causa raíz de los ocho fallos | No demostrable |

Los logs de arranque revisados en REL-02A.8 sirven para lifecycle/redacción de secretos; no son un log de auditoría de operaciones GitHub. El informe de certificación contiene resultados agregados, no trazas por repositorio. No inspeccioné nuevamente el archivo SQLite Personal ni ejecuté llamadas remotas.

## Auditoría de implementación

| Área | Implementación actual y evidencia de código |
|---|---|
| API | `POST /api/github/installations/{id}/sync` llama `IGitHubApplicationService.SynchronizeAsync`; responde 200 con `IsStale` aunque el resultado sea parcial. No acepta filtro de repositorios ni devuelve un ID de ejecución. `src/DeveloperControlCenter.Api/GitHubEndpoints.cs:32-37`; contrato `GitHubSyncResult` en `src/DeveloperControlCenter.Application/GitHub/GitHubContracts.cs:9,19`. |
| Estado | `GitHubConnectionState` combina estados de conexión y resultados de sync (`Connected`, `Offline`, `RateLimited`, `Error`, etc.). `LastSuccessfulSyncAtUtc` solo avanza si ningún repo falla; `LastFullSyncAtUtc` se actualiza al alcanzar el final del loop, incluso si fue parcial. No hay `PartialSuccess` ni registro de ejecuciones. `src/DeveloperControlCenter.Domain/GitHubEntities.cs:13-29`; `GitHubApplicationService.cs:69-123`. |
| Catálogo remoto | `GET https://api.github.com/installation/repositories?per_page=100`, sigue `Link rel=next`, hasta 20 páginas. `GitHubRemoteClient.cs:39-49,100-115`. |
| Por repositorio | GET ramas, commits, PR `state=all`, reviews para cada uno de hasta 100 PR, statuses y Check Runs para hasta 30 commits, y workflow runs. Todos son secuenciales dentro de `GetRepositoryItemsAsync`; commits y PR se consultan en todas sus páginas antes de limitar el material retenido a 100. `GitHubRemoteClient.cs:51-97`. |
| Concurrencia | El bucle de instalación y las consultas anidadas son `await` secuenciales. No hay paralelismo configurado ni gate/single-flight en el servicio GitHub. No se encontró una coordinación GitHub por instalación. Dos POST concurrentes pueden ejecutar recorridos superpuestos; uniqueness ayuda a no duplicar claves, pero no evita carreras de estado/errores. |
| Paginación | `GetAllAsync` conserva todas las páginas y tiene límite de 20. Si hay una página siguiente al alcanzar el máximo, lanza error. No hay checkpoint por cursor/página; el listado de commits y PR puede pagar páginas que luego descarta con `Take(100)`. |
| HTTP y timeout | `HttpClient.Timeout = 30s`, redirecciones deshabilitadas, sin cookies. Autorización solo a HTTPS `api.github.com`; URL siguiente también se valida. `GitHubRemoteClient.cs:15-18,166-184`. |
| Reintentos y rate limit | Máximo 3 intentos para 429 y 403. Distingue rate limit por `X-RateLimit-Remaining=0`, `Retry-After` o texto de límite secundario; espera acotada a 1–60 s, o 1 min para secundario. Un 403 que no parece rate-limit se devuelve sin reintento. No reintenta 5xx ni timeouts. `GitHubRemoteClient.cs:117-145`. |
| Cancelación | El `CancellationToken` del endpoint pasa al servicio, loop, HTTP, lectura del cuerpo y demoras. El loop la revisa entre repos. Si se cancela, los repos ya guardados permanecen; no existe estado `Cancelled`, endpoint de cancelación ni resultado consultable. La página React solo expone botón Sync y `busy`; no muestra progreso ni cancelación (`src/frontend/src/features/github/GitHubPage.tsx:49`). |
| Caché y transacciones | Upsert de repositorios y primer `SaveChanges`; cada repositorio obtiene items y realiza búsqueda individual por cada clave, actualiza stale, preserva datos previos y asociaciones, luego guarda. EF Core hace transacción por SaveChanges, no una transacción para la instalación completa. Un repo fallido se conserva y sus items se marcan stale; éxitos previos ya quedaron confirmados. `GitHubApplicationService.cs:87-123`. Índice único de items: `ControlCenterDbContext.cs:265`. |
| Manejo parcial | Solo `GitHubRemoteException` por repositorio se captura y traduce a stale/error genérico. Si falla la lista de instalación, se marca instalación/repositorios/items con error/stale y se vuelve a lanzar. Excepciones de persistencia, JSON u otras no se convierten en un resultado parcial tipado. |
| Observabilidad | `LastError` y `LastErrorAtUtc` guardan mensaje genérico en `GitHubRepository`; la instalación guarda estado, mensaje, reset rate-limit y timestamps generales. No hay operación, status HTTP, intento, elapsed, ni historial. `GitHubRepositoryView.IsStale` se deriva de error o items stale (`GitHubApplicationService.cs:126-133`). |
| Protección de secretos | `ToRemoteException` descarta el cuerpo remoto y genera mensajes públicos genéricos; no debe añadirse el body ni URL privada a logs. `GitHubRemoteClient.cs:187-198`. La evidencia previa no encontró tokens en SQLite/logs. |

### Permisos efectivos

La interfaz de instalación y el DTO local no exponen permisos efectivos ni alcance de repositorios más allá del catálogo retornado. Un 403 puede significar permisos o límites según headers; una lista exitosa no demuestra todos los permisos de los endpoints secundarios. No se consultó un endpoint remoto adicional ni se cambiaron permisos en esta fase.

## Clasificación de errores según el código

Esta tabla describe la clasificación implementada, no lo que ocurrió en los ocho repositorios.

| Condición | Clasificación actual | Lectura y recuperación recomendada para diseño |
|---|---|---|
| 401 | `InvalidCredentials`; endpoint local 401 | Intervención/autenticación. En un 401 de datos puede ser razonable invalidar el token en memoria y renovar una vez; evitar loops. |
| 403 | `RateLimited` si remaining=0 o señal de límite; de otro modo `InsufficientPermissions`, endpoint 429 o 403 respectivamente | Si permiso denegado: intervención, no retry. Si rate limit: recuperable según reset/Retry-After. Los headers ausentes pueden hacer ambigua la causa. |
| 404 | Estado `Error`, mensaje “recurso no encontrado o no autorizado” | Puede ser borrado/renombrado, no accesible, o recurso ausente; distinguir el endpoint y conservar caché. Requiere reconciliación o intervención según repetición. |
| 409 | Estado `Error` genérico | Puede ser condición válida por endpoint, por ejemplo repositorio vacío al pedir commits; no clasificar sin revisar endpoint/body de forma redactada. Tratar respuestas esperables como `NotApplicable`/vacío si contrato lo confirma. |
| 422 | Estado `Error` genérico | Solicitud/datos rechazados; normalmente requiere corregir request/entrada. No retry ciego. |
| 429 | `RateLimited`; hasta 3 intentos; local 429 | Recuperable tras `Retry-After`/reset; actual espera corta y acotada podría terminar antes del reset real (el valor queda guardado si parsea reset). |
| 5xx | 502/503/504 se mapean `Offline`; otros como 500 quedan `Error`; no hay retry 5xx | Transitorio probable, pero requiere retry limitado con jitter y respeto a Retry-After donde exista; cache debe mantenerse stale. |
| 408 | `Offline`; no hay retry HTTP | Transitorio potencial, con retry acotado. |
| Timeout 30 s | `Offline`, si token no fue cancelado; no se reintenta | Recuperable con retry y timeout por operación ajustado; conservar como timeout, no como desconexión confirmada. |
| Cancelación | Propaga cancelación del token; resultados ya guardados quedan | No es un error remoto. Persistir estado cancelado y progreso; no marcar conexión offline ni limpiar last-success. |
| Red/lectura truncada | `HttpRequestException`, interrupción de body/IO => `Offline`; no reintenta | Transitorio potencial con backoff; distinguir DNS/TLS/conexión/respuesta incompleta sin datos sensibles. |
| Persistencia | No está bajo el catch remoto; falla la petición y puede haber repos anteriores guardados | Error local recuperable solo tras diagnosticar DB; transacción acotada por repo evita daño parcial, pero se necesita registrar etapa y dejar stale/incompleto explícito. |

## Coste de escala: medición y estimación

**Medido:** 26m06.6s y 28m40.8s por recorrido de 275–276 repositorios; 5,409 elementos en el segundo; working set post-sync 190.8 MB, no pico. No se midieron requests HTTP, páginas totales, duración por repo, bytes, pico RAM, número/espera de rate limit ni crecimiento de archivo SQLite durante cada sync.

**Estimación basada en el código (no tráfico capturado):** un repo sin commits/PR requiere al menos 4 consultas lógicas: ramas, commits, pulls y workflow runs. Para 276: cerca de 1,104 requests de recursos, más hasta 3 páginas para listar 276 instalaciones y token exchange si no hay token válido. Si cada repo tiene al menos 30 commits, se añaden hasta 60 requests por repo para status/checks; escenario aproximado: 17,664 requests de recursos para 276, más listado/paginación/reviews. Si se consultan 100 PR por repo, reviews pueden añadir hasta 27,600 requests de primera página, más páginas; este es un techo ilustrativo derivado del límite local `Take(100)`, no una predicción de actividad real. Paginación adicional aumenta las cifras. Los endpoints de commits y PR cargan páginas hasta el límite de 20 aunque solo persisten hasta 100 registros, por lo que su tráfico puede ser mayor que el conjunto retenido.

No debe compararse esta estimación con un presupuesto de rate limit específico sin observar los headers efectivos de la instalación y el tráfico. La serialización explica que el tiempo crezca con la suma de latencias; no permite identificar por sí sola la causa del tiempo real ni de los stale.

## Causas confirmadas y no confirmadas

**Confirmado por código/evidencia:** falta observabilidad por operación y repositorio; el endpoint no permite selección; el recorrido es secuencial; algunas colecciones están truncadas; la conexión y el resultado del sync comparten estado; existen errores parciales persistidos de forma genérica; la interfaz no ofrece progreso/cancelación; ambos syncs fueron parciales con 8 stale y no movieron last-success.

**No confirmado:** que los stale se debieran a permisos, repositorio eliminado/renombrado, límite primario/secundario, endpoint vacío, problema transitorio, timeout o persistencia. Tampoco está confirmado que las 8 fallas fueran la misma operación o causa.

## Recomendación inmediata

No repetir el sync global para diagnosticar. Priorizar instrumentación segura de una ejecución futura (por repo/operación y clasificación sin body/token), seguida de recuperación selectiva de stale. El plan técnico por etapas está en [`docs/design/GitHub-Synchronization-Improvement-Plan.md`](../design/GitHub-Synchronization-Improvement-Plan.md).

No se modificó código ni base de datos; esta auditoría no certifica permisos efectivos y no resuelve la causa original de los ocho errores.
