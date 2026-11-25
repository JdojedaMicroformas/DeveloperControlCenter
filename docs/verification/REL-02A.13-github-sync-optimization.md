# REL-02A.13 — Optimización de sincronización GitHub

**Dictamen: PARCIAL**
**Rama:** `feature/REL-02-integrations-certification`
**Base:** `59dbe8b4e70be69d4f4cd2732889755377276557`
**Fecha:** 2026-11-24

## Cambios implementados

- El frontend inicia Discovery, Full, Monitored, Selected, RetryStale y Project mediante endpoints locales que responden HTTP 202. La página consulta el job en intervalos de 1.5 s, muestra estado y progreso persistido del run, y ofrece cancelación.
- Un `BackgroundService` supervisa trabajos con un `Channel` acotado (capacidad predeterminada 8, configurable). Permite dos trabajos de instalaciones distintas de forma predeterminada y rechaza dos jobs activos para la misma instalación.
- Cada job crea un scope propio de DI; no se comparte un `DbContext` entre jobs. Dentro del servicio, la lectura remota por repositorio usa `Parallel.ForEachAsync` con canal de resultados acotado a la concurrencia configurada. El consumidor único actualiza SQLite secuencialmente por repositorio, guardando resultados parciales confirmados y progreso después de cada persistencia.
- La concurrencia remota por repositorio por defecto es 3 (configurable 1–5). Un semáforo compartido limita solicitudes HTTP de todas las instalaciones (por defecto 8, configurable 1–20).
- Los tokens de instalación se renuevan bajo un semáforo por App/instalación, evitando emisiones simultáneas redundantes.
- Se agregó coordinación conservadora de rate limit por instalación: `Retry-After`, reset primario, pausa secundaria conservadora de 60 s y cancelación de la espera. Retry transitorio de red, timeout, HTTP 408/5xx y rate limit queda limitado a tres intentos totales por solicitud; backoff transitorio usa jitter.
- No se agregaron tablas ni migraciones. Las ejecuciones iniciadas conservan el historial `GitHubSyncRun` existente; no se modificó el comportamiento de caché o las relaciones manuales.

## Contratos

| Operación | Ruta | Resultado |
|---|---|---|
| Iniciar Full/Discovery/Monitored/Selected/RetrySelected/RetryStale | `POST /api/github/installations/{id}/sync-jobs/{mode}` | 202 con `jobId`, modo y hora solicitada; 409 si esa instalación tiene un job activo; 503 si la cola está llena |
| Iniciar Project | `POST /api/github/installations/{id}/projects/{projectId}/sync-jobs` | 202 |
| Consultar job y progreso de run | `GET /api/github/sync-jobs/{jobId}` | estado de job más `GitHubSyncRunView` cuando el run ya fue creado |
| Consultar job activo al volver a GitHub | `GET /api/github/installations/{id}/sync-jobs/active` | estado activo; 204 si no hay uno |
| Cancelar | `POST /api/github/sync-jobs/{jobId}/cancel` | 204 si acepta cancelación; 409 si ya no existe/terminó |

Los endpoints síncronos previos se mantienen por compatibilidad y aún pueden esperar el sync completo. La UI actual usa el contrato asíncrono. Este comportamiento legado es una limitación pendiente.

## Pruebas y mediciones

### Automatizadas

- Job HTTP de fondo con SQLite temporal: 202, consulta de job, run persistido, 20 repositorios sintéticos y máximo observado dentro del límite configurado.
- Límite HTTP compartido: seis instalaciones con handler HTTP simulado; máximo observado exactamente 2 con configuración 2.
- El gate global se mantiene durante la recepción del cuerpo de respuesta: handler simulado con dos instalaciones y límite 1, máximo observado 1.
- Benchmark remoto sintético: 276 repositorios, 8 ms de latencia fija por consulta de actividad, tres repeticiones por nivel. El simulador vio 277 solicitudes por repetición (1 catálogo + 276 consultas de repositorio). Memoria: pico de working set muestreado del proceso de pruebas; no es memoria aislada del worker.

| Repositorios simultáneos | Duraciones (ms) | Mediana (ms) | Rango (ms) | Pico working set (bytes) | Máximo repo concurrente |
|---:|---:|---:|---:|---:|---:|
| 1 | 3516, 3541, 3545 | 3541 | 29 | 88,907,776 | 1 |
| 2 | 1899, 2232, 2243 | 2232 | 344 | 85,528,576 | 2 |
| 3 | 1485, 1496, 1501 | 1496 | 16 | 84,353,024 | 3 |
| 5 | 895, 914, 927 | 914 | 32 | 84,402,176 | 5 |

Las mediciones cubren solo el tramo remoto simulado y su concurrencia. No son tiempos end-to-end de EF/SQLite ni predicen rendimiento real de GitHub. La regresión existente de 276 repositorios/8 fallos valida persistencia e idempotencia, pero no se midió duración de persistencia separada por los cuatro niveles de concurrencia.

### Evidencia anterior y no repetida en vivo

- Los escenarios REL-02A.10–A.12 siguen respaldados por la suite simulada existente; el benchmark no llamó a GitHub.
- No se hizo sincronización real ni se leyó o modificó SQLite Personal.
- No se modificaron credenciales o permisos GitHub.
- React Doctor debe registrarse según el nuevo intento de validación; no se cambiarán dependencias para sortear DNS.

## Limitaciones y riesgos abiertos

1. Los jobs de la cola y su estado inicial `Queued` viven en memoria. Una caída abrupta antes de que el worker cree el `GitHubSyncRun` puede perder un job aceptado; no hay tabla de jobs persistidos ni reanudación automática. Los runs iniciados sí están en SQLite y la recuperación de arranque los marca `Interrupted`.
2. En el estado de job se reporta el run persistido (repositorios descubiertos/correctos/fallidos y requests), pero no existe un contador independiente y durable de `currently processing`, operaciones por repo, skipped/cancelled ni motivo de pausa rate-limit.
3. Los contratos síncronos antiguos continúan disponibles y pueden bloquear su request. La UI ya consume los endpoints 202.
4. La espera compartida de rate limit es por instalación, no por `X-RateLimit-Resource`; es conservadora y puede pausar recursos no afectados de esa instalación. Falta prueba dedicada de propagación de cancelación durante una pausa secundaria larga.
5. El límite HTTP se prueba contra handler simulado. No hay medición real de consumo de rate limit ni GitHub live por restricción de alcance.
6. El benchmark no mide ciclo SQLite completo para cada concurrencia ni prueba escenarios 276/8 en cada setting. El resultado es suficiente para confirmar el control del grado de concurrencia, no para certificar optimización end-to-end.

Estas limitaciones impiden declarar todos los criterios de aceptación completos; no se ocultan bajo la certificación de pruebas simuladas.

## Validaciones

Resultados de cierre en esta rama:

- `dotnet build DeveloperControlCenter.sln -c Release`: aprobado, 0 advertencias y 0 errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build`: aprobado, 167/167 (41 unitarias, 123 integración y 3 launcher). La suite completa corrió después del build; no es solo la suma de pruebas filtradas. Incluyó fixtures y SQLite temporal, sin SQLite Personal ni llamadas reales a GitHub.
- `npm run build`: aprobado (TypeScript y Vite production).
- `npm run lint`: aprobado, sin diagnósticos.
- `dotnet ef migrations has-pending-model-changes --no-build --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --configuration Release`: aprobado; no hay cambios de modelo pendientes. EF informó que la herramienta 10.0.9 es anterior al runtime 10.0.13.
- Conteo de migraciones versionadas antes/después: 17; no se agregó migración en A.13.
- `git diff --check`: aprobado antes de registrar los cambios. Git mostró avisos de normalización LF/CRLF en archivos existentes; no reportó errores de whitespace.
- React Doctor: no ejecutable por DNS; `npx` devolvió `ENOTFOUND registry.npmjs.org`. No se modificaron dependencias para sortearlo.
- Revisión de cambios: no se agregaron bases SQLite, archivos `.env`, binarios de distribución ni credenciales reales. El escaneo por patrón encontró una cadena sintética `ghp_...` en un fixture de prueba que valida la redacción; inspeccionada, es un valor repetido ficticio y no una credencial. No se encontró bloque PEM.

El primer `dotnet ef migrations has-pending-model-changes` ejecutado mientras .NET compilaba en paralelo terminó con “Build failed”; repetido en solitario con `--no-build` produjo el resultado indicado. No se aplicaron migraciones.

Ninguna validación empleó SQLite Personal, realizó llamadas reales a GitHub ni modificó recursos remotos. Se confirmó que existen 17 migraciones antes y después; no se aplicaron ni agregaron migraciones. Commit de implementación: `f827f22` (`feat(github): add bounded background synchronization`).

## Seguridad

La coordinación solo afecta llamadas GET y el POST existente para emitir token de instalación. El gate opera dentro del cliente compartido, conserva `AllowAutoRedirect=false` y validación `api.github.com`. Logs de worker contienen solo ID local de job y tipo de excepción; no registran token, cuerpo ni clave privada.

## Addendum REL-02A.13.1 — 2026-11-24

La continuación incorporó persistencia previa a aceptación mediante `GitHubSyncJob`, claves de idempotencia, exclusión única de jobs activos por instalación, progreso recuperable y reconciliación sin reejecución automática. También centralizó los contratos legados en el mismo pipeline de jobs. El detalle de estado y la evidencia nueva están en [REL-02A.13.1](REL-02A.13.1-github-sync-durability.md).

El resultado permanece **PARCIAL**. En esta sesión pasó 1/1 la prueba focal de admisión HTTP, idempotencia y recuperación de un job encolado tras reiniciar un host aislado. La suite completa y la corrida enfocada de benchmark/cancelación no terminaron antes del timeout de VSTest. El benchmark end-to-end está agregado, pero sus mediciones no se consideran obtenidas. Las cifras del informe principal son evidencia histórica de A.13, solo del tramo remoto simulado y no cambian de alcance por las modificaciones posteriores.

Se agregaron las migraciones 18 y 19 (total 19). No se aplicaron a una base persistente. React Doctor sigue pendiente por `ENOTFOUND registry.npmjs.org`. No se usó GitHub real ni SQLite Personal.

## Addendum REL-02A.13.2 — 2026-11-25

La suite completa sigue sin certificarse. Un test mínimo UnitTests falló antes de ejecutar casos: la traza registra `SocketException 10013` en la comunicación local de `testhost` y VSTest devuelve TRX con 0 tests. Una prueba mínima de Launcher pasó 1/1 y la prueba de admisión durable de IntegrationTests pasó 1/1. El benchmark A.13.1 se ejecutó aislado: blame falló al conectar con `datacollector`; sin blame el método llegó a estar activo pero no produjo resultado durante más de 10 minutos. No se obtuvieron métricas.

El diagnóstico completo, comandos para una sesión normal PowerShell y la matriz pendiente están en `docs/verification/REL-02A.13.2-github-final-certification.md`. Dictamen consolidado A.13/A.13.1: **PARCIAL**. La evidencia VSTest prueba una denegación Winsock en la sesión, pero el test del Launcher pasó; no se afirma un bloqueo uniforme del runner ni un defecto de aplicación sin resultados del usuario.
