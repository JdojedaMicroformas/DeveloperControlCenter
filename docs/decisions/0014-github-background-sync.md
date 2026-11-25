# ADR-0014: Sincronización GitHub local en segundo plano con concurrencia acotada

- **Estado:** Aprobada para implementación en REL-02A.13; certificación de alcance parcial.
- **Fecha:** 2026-11-24

## Contexto

Una sincronización de cientos de repositorios excede el tiempo razonable de un request HTTP. La ejecución previa era secuencial y mantenía una operación de aplicación scoped durante toda la sincronización. SQLite admite múltiples lectores, pero sus escrituras requieren una estrategia controlada; no se puede compartir `DbContext` entre operaciones concurrentes.

## Decisión

1. Mantener los endpoints y casos de uso existentes para compatibilidad. La UI nueva inicia jobs locales con HTTP 202 y consulta el estado por polling.
2. Usar un `BackgroundService` supervisor con `Channel` acotado. Valores iniciales: cola 8, dos jobs simultáneos de instalaciones distintas, concurrencia 3 por repositorio (configurable 1–5) y límite HTTP compartido 8 (configurable 1–20).
3. Una instalación solo puede tener un job aceptado activo. El coordinador reserva esa instalación hasta que el job termina o se cancela.
4. Cada job crea un scope de DI propio. Para una instalación, el pipeline mantiene un productor con paralelismo acotado, resultados en un canal de capacidad equivalente y un solo consumidor que persiste un repositorio por vez. No se hacen llamadas HTTP dentro de transacciones SQLite.
5. La caché y el timestamp de éxito de cada repositorio solo cambian después de recuperar y persistir su respuesta completa. Errores conservan elementos previos y marcan stale según las reglas existentes.
6. Un gate HTTP singleton impone un máximo global entre instalaciones. El rate limit confirmado pausa de forma conservadora solicitudes de la misma instalación; `Retry-After`/reset se respetan, y el token se renueva bajo un gate por instalación.
7. Reintentos automáticos: máximo tres intentos totales para red, timeout, 408, 5xx y rate limits. No se reintentan permisos/autenticación permanentes, 404, validación, cancelación o repositorio vacío.
8. CancellationToken fluye por cola activa, HTTP, pausa y backoff; los resultados ya confirmados permanecen. Runs iniciados continúan usando historial existente. La aplicación no retoma automáticamente jobs después de un cierre.

## Consecuencias

- La UI deja de esperar al recorrido remoto completo y puede consultar progreso registrado por run.
- Las escrituras SQLite se serializan por run y se acotan por repositorio; los resultados anteriores sobreviven a fallo/cancelación.
- Los endpoints síncronos anteriores siguen siendo un camino potencialmente largo, por lo que la migración de consumidores externos queda pendiente.
- La cola aceptada no es durable antes de iniciar el run. Una caída en esa ventana puede perder un job queued. Persistir la cola y agregar contadores finos de progreso requiere un incremento posterior con migración y recuperación explícita.
- El rate limit no se particiona aún por recurso. La pausa conservadora reduce riesgo de exceder límites a costa de pausar operaciones no afectadas.
- Las latencias simuladas no se extrapolan a GitHub real.

## Alternativas descartadas

- `Task.Run` fire-and-forget: no ofrece supervisión ni cierre ordenado.
- Un `DbContext` por tarea compartiendo servicio: viola thread safety de EF Core.
- Paralelismo sin límite por repositorio: puede saturar rate limit y memoria.
- SignalR: no es necesario para una app local; polling moderado satisface la UI.
- Reanudar automáticamente después del reinicio: podría emitir un volumen grande de lecturas remotas sin autorización nueva.

## Validación

La evidencia y limitaciones quedan registradas en `docs/verification/REL-02A.13-github-sync-optimization.md`. El benchmark simulado valida concurrencia 1/2/3/5 y el gate global; la suite de persistencia se mantiene separada. No se usó GitHub real ni SQLite Personal.

## Addendum — REL-02A.13.1 (2026-11-24)

Se sustituye la cola únicamente en memoria como fuente de verdad por `GitHubSyncJob` persistido en SQLite antes de devolver HTTP 202. El canal acotado contiene solo IDs para despacho. Se usa idempotencia por instalación y hash del alcance, índice único filtrado para un job activo por instalación y transición condicional `Queued → Running`. Una aceptación cuyo canal ya no admite el ID se marca `Interrupted` y devuelve 503; los duplicados con mismo payload devuelven el registro existente y un payload distinto produce 409.

Los endpoints síncronos se conservan por compatibilidad, pero admiten y esperan el mismo job. El arranque marca trabajos activos como `Interrupted`, conserva el alcance/progreso y no los reanuda automáticamente. El usuario puede pedir un retry explícito que genera otra ejecución.

El progreso relevante se persiste por repositorio en el run y se proyecta al job; no se escribe por cada request. `WaitingForRateLimit` no se introduce como estado: se expone el reset conocido. Se agregaron las migraciones 18 y 19. El índice y la reconciliación tienen evidencia de código y una prueba aislada aprobada de admisión/idempotencia/reinicio. La suite completa, benchmark end-to-end, pruebas de proceso hijo para cierres abruptos y certificación de todas las ventanas de cancelación siguen sin completarse; por tanto, esta decisión conserva dictamen de implementación **PARCIAL** hasta obtener esos resultados. La evidencia está en `docs/verification/REL-02A.13.1-github-sync-durability.md`.
