# REL-02A.14D.2 — Corrección puntual de métricas Discovery

Fecha: 2026-11-30, America/Mexico_City. Rama `feature/REL-02-integrations-certification`. Base `ba703165bf17d24868e7ff9c7ea1155f1fdf6fdb`.

Commit funcional: `6f7c1bdd55d1c6713da51a94bdce657c46f9f80a`.

**Dictamen vigente: COMPLETO**, tras la validación de [REL-02A.14D.2A](REL-02A.14D.2A-cancellation-durability-fix.md).

**Dictamen al cierre del diagnóstico: PARCIAL.** GH-DEF-01 quedó corregido y sus siete pruebas aprobaron. La validación relacionada conservaba un fallo intermitente de cancelación en Full, descrito abajo.

## Corrección GH-DEF-01

En `GitHubApplicationService.SynchronizeCoreAsync`, Discovery terminaba antes del guardado de progreso por repositorio, que era la única ruta que copiaba el total de intentos HTTP al run. Las filas de operación sí se guardaban. La corrección prepara el total y las filas de diagnóstico juntos antes de guardar el estado terminal de Discovery.

La ruta cubre éxito, error remoto, cancelación, error de persistencia recuperable y demás excepciones. Los diagnósticos en memoria quedan disponibles si se revierte el guardado terminal y se vuelve a cargar el run todavía en curso. Si ya existe un estado terminal, se conserva. Discovery no descarga actividad por repositorio y no produce PartialSuccess. El cierre abrupto o una base que sigue sin aceptar escrituras pueden impedir guardar los intentos aún en memoria. La política de recuperación durable existente sigue aplicando.

El contrato conserva un incremento por intento instrumentado. Incluye el POST de autenticación cuando se emite un token, cada página de catálogo, el intento fallido y su eventual reintento. El contador de reintentos describe un subconjunto. Un error local sin envío aporta cero. Job, DTO y endpoints siguen tomando el total persistido con las columnas existentes.

Archivos funcionales:

- `src/DeveloperControlCenter.Infrastructure/GitHub/GitHubApplicationService.cs`
- `tests/DeveloperControlCenter.IntegrationTests/DiscoveryCounterDiagnosticTests.cs`
- `tests/DeveloperControlCenter.IntegrationTests/GitHubApiTests.cs`

El cambio se limita a Discovery. Se conserva la lógica de Full, Selected, Monitored, Stale y Project. No hay migración, cambios en React, dependencias, versión ni actualización de filas históricas de 0.1.4.

## Validación

Las cuatro reproducciones anteriores usaron tres páginas de 100, 100 y 78 repositorios en los casos exitosos. La regresión comprueba run, job durable, suma de operaciones y persistencia al reabrir SQLite. Los casos de cancelación, JSON malformado y rechazo del primer guardado terminal ejercitan la conservación de los intentos después de registrar actividad.

| Caso | GET catálogo | POST autenticación | Reintentos incluidos | Total previo | Total comprobado con corrección |
|---|---:|---:|---:|---:|---:|
| Token nuevo | 3 | 1 | 0 | 0 | 4 |
| Token en caché | 3 | 0 | 0 | 0 | 3 |
| HTTP 503 y recuperación | 4 | 1 | 1 | 0 | 5 |
| HTTP 403 terminal | 2 | 1 | 0 | 0 | 3 |
| Cancelación con página 2 en curso | 2 | 1 | 0 | No medido | 3 |
| JSON malformado en página 2 | 2 | 1 | 0 | No medido | 3 |
| Primer guardado terminal rechazado | 3 | 1 | 0 | No medido | 4 |

Las pruebas existentes de catálogo y recuperación verifican también los totales de Full, Selected, Monitored y Stale contra el detalle. Toda nueva ejecución de pruebas usa HTTP simulado y SQLite temporal. Las evidencias de ejecución se conservan localmente en `.artifacts/rel-02a-14d-2/`.

- Build Release final: 0 advertencias y 0 errores.
- Discovery final: 7/7, incluidos los cuatro casos originales. `discovery-certified.trx`.
- Regresión de cierre del launcher: 1/1. `launcher-shutdown.trx`.
- EF Core: sin cambios de modelo pendientes. El CLI 10.0.9 informó que el runtime es 10.0.13. La comprobación usa el factory de diseño con SQLite en memoria.

Las primeras tandas extensas detectaron intermitencia. Se observaron un timeout en la cancelación nueva, fallo de Full, timeout en recuperación selectiva y un `SQLite Error 5: database is locked` en otra ejecución de Discovery. Full y recuperación selectiva aprobaron en tandas posteriores. En el arnés Discovery se retiró el scheduler de alertas del fixture y se sustituyó el sondeo rápido por una señal tras guardar el job terminal. Ambas son decisiones del arnés y no cambian la aplicación. La causa de todos los fallos intermitentes no se ha demostrado. La corrida final de Discovery cerró los siete casos en un grupo aislado.

La tanda relacionada del binario final pasó 41/42. Incluyó verificación de los modos Full, Selected, Monitored y Stale, diagnóstico HTTP, admisión durable, seis escenarios de terminación abrupta y recuperación. El caso existente de cancelación de Full durante el commit SQLite devolvió HTTP 409 en lugar de 204. En la repetición focal se agotó la espera de la señal de cancelación observada por el worker. El otro caso Full de esa repetición aprobó. Ese trabajo recorre el modo Full, cuyas asignaciones de métricas y persistencia no fueron cambiadas por el parche Discovery. Evidencia: `related-certified.trx` y `legacy-cancellation-recheck.trx`.

Con el mismo filtro de una sola prueba, la línea base y el commit corregido aprobaron 1/1 cada uno. El caso también aprobó en la primera tanda amplia antes del ajuste final del arnés. Esta comparación confirma que puede pasar en ambas revisiones, pero no explica los dos fallos posteriores en tandas con otras pruebas. Se conserva el riesgo de intermitencia. Evidencia: `baseline-full-cancel.trx` y `patched-full-cancel-single.trx`.

Para este cambio limitado, la suite completa no sustituye la resolución del fallo focal. La validación necesaria antes de dar luz verde al empaquetado es cerrar la regresión de cancelación Full o aceptar explícitamente el riesgo con evidencia comparativa. Los 196/196 de 0.1.4 son evidencia histórica, y esta fase no repitió la suite completa ni el benchmark.

## Pendientes corporativos

**Commit Status.** Las consultas ya autorizadas en 14D respondieron HTTP 200 con cero registros en el alcance. Hay 28 registros históricos fuera del conjunto autorizado. El procesamiento de datos sintéticos está cubierto por la regresión existente. La aceptación expresa de la limitación para datos reales actuales sigue pendiente.

**Permisos.** Pedir al propietario de la organización que entre a **Your organizations → Settings → Third-party Access → GitHub Apps → Configure → Permissions** para la instalación corporativa y verifique el alcance de repositorios que muestra la instalación. Si además administra la App, revisar el registro mediante **Settings → Developer settings → GitHub Apps → Edit → Permissions & events**. Si la App pertenece a una organización, consultar su registro desde la configuración de la cuenta propietaria. Fuentes oficiales: [revisión de instalaciones](https://docs.github.com/en/enterprise-cloud%40latest/apps/using-github-apps/reviewing-and-modifying-installed-github-apps) y [configuración del registro](https://docs.github.com/en/apps/maintaining-github-apps/modifying-a-github-app-registration).

De cada categoría registrar la fecha y una tabla redactada con nivel declarado en el registro, nivel concedido visible en la instalación y estado de aprobación pendiente, si aparece. El nivel requerido para **Metadata, Contents, Pull requests, Checks, Commit statuses y Actions** es `Read-only`. Si una pantalla agrupa permisos o no muestra un nivel exacto, indicar «no visible» y conservar por separado la evidencia funcional de 14D. Compartir solo esos campos, sin IDs, repositorios privados, tokens, claves ni capturas con datos sensibles. Revisar los niveles y salir de la configuración sin guardar ni aprobar cambios.

## Plan diferencial para el candidato portable 0.1.5

1. Actualizar los metadatos de versión aplicables y preparar `RELEASE-NOTES-0.1.5.md` cuando se autorice el candidato. Fijar el commit fuente y construir en un snapshot Git limpio, con `npm ci`, build y lint React y build/publish Release autocontenido win-x64.
2. Auditar npm y NuGet con transitivas, incluyendo el grafo de publicación win-x64. Generar el ZIP con `scripts/Publish-PortableWindows.ps1` en carpeta nueva. Registrar manifest, commit, estado real de auditorías, versión y SHA-256. Inspeccionar integridad, runtime, assets y ausencia de secretos, bases y archivos de desarrollo.
3. Extraer fuera del repositorio. Iniciar con SQLite temporal aislada y certificar HTTP, React, cierre y lock. Ejercitar Discovery simulado en la regresión de código y verificar con los binarios versionados la compatibilidad 19→19 sobre una copia sintética. Comparar integridad, FK, identidades e historial antes y después, incluido un run anterior con total cero. Corroborar ausencia de migraciones y conservación de datos.
4. Reutilizar las pruebas históricas de migración 14→19, WAL y recuperación, regresión del motor, idempotencia, aislamiento y resultados de GitHub previamente aprobados. No hace falta reproducir la actualización desde una versión antigua ni volver a sincronizar los repositorios monitorizados solo por este cambio. Repetir las comprobaciones que dependen de los nuevos binarios y los totales de Discovery.
5. Si se autoriza actualizar Personal, preservar 0.1.4 y respaldar SQLite con el mecanismo consistente ya certificado. Validar ruta y esquema 19, ejecutar un solo Discovery real autorizado y cotejar suma de intentos de operación con run y job. Verificar catálogo, selección, caché e historial anteriores. Conservar los ceros históricos sin reinterpretarlos. La prueba debe usar los totales observados y considerar un POST de token si ocurre.

## Cierre de diagnóstico de la intermitencia de cancelación SQLite

### Qué cambia GH-DEF-01

La comparación `ba70316..6f7c1bd` identifica un solo archivo de producto modificado, `src/DeveloperControlCenter.Infrastructure/GitHub/GitHubApplicationService.cs`. En `SynchronizeCoreAsync`, `StageDiscoveryMetrics` se llama solo en modo Discovery. En el catch de persistencia, el filtro que evita volver a tocar un run terminal aplica a Discovery. En Full permanecen las llamadas de guardado por repositorio y la consolidación con `Flush` y `FlushAll`, los mismos estados terminales, los mismos tokens y las mismas transacciones. Discovery vuelve antes del canal y de la escritura por repositorio usados por Full. Ambos modos comparten `Record`, el guardado inicial de run y los bloques de cancelación y error, con el agregado de métricas condicionado a Discovery.

La admisión, el semáforo de cupo e instalación, el token enlazado del worker y la finalización en `GitHubSyncJobQueue` permanecen en el mismo código. `ProcessAsync` libera la admisión en `finally`; el slot de canal se libera al leer el job. `GitHubEndpoints` traduce el resultado de `CancelAsync` a 204 o 409. No hay cambios de esquema ni de proveedor SQLite. La prueba objetivo no cambió. Dos pruebas del grupo relacionado incorporan aserciones de métricas en el parche, y una de ellas añade un Selected sintético. Las 42 identidades del filtro son las mismas y los tiempos del grupo no son una comparación de rendimiento.

### Contrato y ventanas

La prueba exacta es `DeveloperControlCenter.IntegrationTests.GitHubApiTests.CancellationDuringSqliteCommitRollsBackUncommittedCacheChanges` en `tests/DeveloperControlCenter.IntegrationTests/GitHubApiTests.cs`. `CancellationFixture` crea una base Testing exclusiva, instala credenciales falsas en memoria, ejecuta un Full inicial y obtiene el SHA de la caché y la última fecha de éxito. El siguiente Full prepara un commit sintético adicional. `SqliteCancellationBarrier` registra la transacción que contiene la escritura y `SqliteCommitCancellationBarrier.TransactionCommittingAsync` pausa justo antes del commit del proveedor, con el escritor todavía retenido.

La prueba solicita la cancelación tras esa señal. `GitHubSyncJobQueue.CancelAsync` lee el job, comprueba si el run ya es terminal y señala el token antes del UPDATE condicional de `CancelRequested`. EF sale de la transacción al cancelar. El catch de `SynchronizeCoreAsync` revierte una transacción todavía activa, limpia el tracker, recarga el run y alcanza `PersistenceCancellationObserved`, antes de guardar el run `Cancelled`. La prueba llama a `ReleaseAll`, lo que permite que el endpoint escriba el job y el servicio escriba el run al mismo tiempo. El worker llega a `WorkerCancellationObserved` si recibe la cancelación y luego `CompleteFromRunAsync` persiste el job terminal. La liberación del escritor de caché puede comprobarse indirectamente por rollback, integridad y una apertura posterior. La liberación de admisión se prueba mediante un Full posterior. La hora exacta de liberación y ese Full posterior no se pueden afirmar si el caso aborta antes.

Un 409 es coherente para una solicitud tardía cuando la ejecución ya terminó, y también puede surgir si el cambio condicional pierde contra otro estado que no es `Cancelled` o `Interrupted`. La prueba espera 204 porque la solicitud se envía con la transacción detenida antes del commit y el hook de persistencia confirma que se observó su cancelación. Un 409 en esta prueba no demuestra por sí mismo que se completó el commit de caché. Si el endpoint ya respondió 204 y falta el hook del worker, la aserción de espera lanza timeout. El fixture libera las señales en `DisposeAsync`, cierra cliente y host, limpia pools y conserva exclusivamente la SQLite sintética para inspección. La prueba conserva sus aserciones de rollback, huella, fecha, integridad, estado y admisión posterior.

### Campaña controlada del 30 de noviembre de 2026

PowerShell normal de Windows 5.1, SDK .NET 10.0.402, Release, snapshots Git independientes, paquetes restaurados desde la caché local, SQLite Testing exclusiva por prueba y HTTP simulado. El filtro de 42 pruebas se recuperó de la tanda relacionada anterior. Se usaron las mismas opciones VSTest y el paralelismo de xUnit existente en ambas revisiones. Los procesos de prueba se programaron por pares y se alternó el orden inicial. El primer TRX se recuperó tras un error del script de PowerShell al procesar stderr. Su resultado fallido se retuvo, y su código de salida no quedó capturado.

| Orden | Revisión | Grupo | Resultado | Duración total |
|---:|---|---|---|---:|
| 1 | Base | Aislada | 0/1, 204 y timeout del hook del worker | 27,0 s |
| 2 | Parche | Aislada | 1/1 | 14,2 s |
| 3 | Parche | Aislada | 0/1, HTTP 409 | 11,1 s |
| 4 | Base | Aislada | 0/1, 204 y timeout del hook del worker | 25,2 s |
| 5 | Base | Aislada | 1/1 | 10,2 s |
| 6 | Parche | Aislada | 1/1 | 10,9 s |
| 7 | Parche | Aislada | 0/1, HTTP 409 | 10,8 s |
| 8 | Base | Aislada | 0/1, 204 y timeout del estado terminal | 30,5 s |
| 9 | Base | Aislada | 1/1 | 10,9 s |
| 10 | Parche | Aislada | 1/1 | 11,5 s |
| 11 | Base | Relacionada 1 | 42/42 | 109,0 s |
| 12 | Parche | Relacionada 1 | 42/42 | 108,5 s |
| 13 | Parche | Relacionada 2 | Interrumpida, sin TRX ni conteo válido | — |

Saldo aislado: base 2/5 y parche 3/5. La comparación relacionada completó un par con 42/42 por revisión. Se detuvo la segunda ronda tras reproducir el defecto en ambas revisiones y capturar la excepción en la línea base. No se iniciaron los órdenes 14 a 16. Los datos de la traza adicional provienen de dos ejecuciones diagnósticas sobre una tercera copia, fuera de la comparación: la primera pasó y la segunda falló con 409. Los compiles y la captura diagnóstica adicional coincidieron en tiempo con parte del grupo relacionado. Los fallos aislados originales ya se habían producido y no se usa la duración de esa tanda para extraer conclusiones de rendimiento.

### Causa demostrada y evidencia durable

**Clasificación B. Defecto preexistente del producto.** En la segunda traza de la línea base se observó la siguiente secuencia UTC:

1. `18:17:17.781`: la transacción con la escritura de caché alcanza `TransactionCommittingAsync` antes del commit del proveedor.
2. `18:17:17.782` a `18:17:17.844`: el test solicita la cancelación, el endpoint señala el token, se cancela el guardado con la transacción ya cerrada al observar el evento EF y el servicio alcanza `PersistenceCancellationObserved`.
3. `18:17:17.847` a `18:17:17.878`: las dos rutas reanudan los guardados. El guardado del run `Cancelled` falla con `DbUpdateException` cuya excepción interna es `SQLite Error 5: database is locked`.
4. `18:17:17.935`: `ProcessAsync` guarda el job `Failed` con categoría `Persistence`. La ruta de error no vuelve terminal al run. A las `18:17:18.043` el endpoint responde HTTP 409. Esa respuesta corresponde a la carrera de persistencia, con el original aún en curso al solicitar el cancel.

La identidad del titular exacto del lock SQLite durante cada error no está medida. El disparador comprobado es que el guardado de cancelación puede fallar después del rollback y propagarse al worker como excepción de persistencia. Como el `SaveChangesAsync` de ese camino está dentro del catch de cancelación, el catch hermano de persistencia del mismo método no puede capturarlo. El worker toma su ruta general de fallo y omite la señal `WorkerCancellationObserved`. Según qué escritura gane, el endpoint puede haber respondido 204 al registrar la solicitud antes de que el job falle, o puede ver el job ya fallido y devolver 409. En el orden 8 el run sí quedó `Cancelled` mientras el job quedó `CancelRequested`. El punto exacto que impidió terminar ese job no se capturó en la traza.

Los cinco fixtures fallidos quedaron íntegros, con cero FK inválidas, tres elementos y sin el elemento sintético no confirmado. Se pudo abrir en exclusividad cada archivo principal tras el cierre. Los órdenes 1, 3, 4 y 7 conservaron job `Failed/Persistence` con run `Running`. El orden 8 conservó el par `CancelRequested/Cancelled`. En los casos aprobados se observa el elemento sintético después del Full de seguimiento que la prueba ejecuta tras comprobar el rollback. El par inconsistente puede impedir una sincronización posterior hasta la reconciliación del host. Es un fallo de estado durable aunque el rollback de caché funcione. La prueba hizo visible el defecto y una ejecución exitosa aislada no lo descarta.

Los detalles consultables están en `.artifacts/rel-02a-14d-2/cancellation-regression/`: `Run-CancellationRegression.ps1`, `campaign-20261130-180817060/plan.json`, `summary.json`, `stop-reason.json`, TRX y logs individuales dentro de la campaña y `synthetic-fixtures.json` con identificadores sintéticos y correlación por intervalo TRX. El log del intento 13 se conservó sin inferir resultados. `instrumented-baseline-2.trace.log` registra las señales, transacción, excepción y respuesta HTTP del caso diagnóstico. Ninguna instrumentación se añadió a código o pruebas versionadas.

### Corrección propuesta y decisión de liberación

Conservar GH-DEF-01. Antes de liberar 0.1.5, revisar una corrección independiente para la finalización de cancelación. Mantener la señal al token antes de esperar escrituras SQLite, para que el rollback libere al escritor. Tras el rollback, coordinar las escrituras del endpoint y el worker para un job. Hacer idempotente la finalización, releer estados bajo la coordinación y proteger el paso de run y job a un par terminal coherente mediante una transacción local. Para `SQLITE_BUSY` o `SQLITE_LOCKED`, reintentar solo la persistencia de cancelación, de forma acotada y con un contexto limpio, sin reejecutar sync. Si el almacenamiento sigue indisponible, preservar la recuperación durable y evitar anunciar una cancelación ya guardada. Mantener 409 para solicitudes realmente tardías o inválidas.

Demostrarlo primero con barreras que controlen ambas órdenes de escritura tras el rollback, y un fallo de persistencia inyectado. Mantener la exigencia de 204 para la solicitud válida, rollback de caché y fecha exitosa, estado final coherente, integridad, liberación de admisión y Full posterior. Conservar también el caso separado de cancelación tardía que exige 409. Cambiar únicamente el arnés para aceptar ambos códigos ocultaría el defecto observado. La propuesta espera revisión.

**Estado al cierre de esa campaña: PARCIAL.** El hallazgo no requería revertir GH-DEF-01. Quedó pendiente resolver el defecto de cancelación y ejecutar una sola regresión completa sobre el candidato corregido.

### Cierre técnico posterior

REL-02A.14D.2A corrigió la persistencia de cancelación y la proyección del resultado al job. El candidato final aprobó 10/10 repeticiones aisladas, tres tandas de 54/54 y 208/208 pruebas de regresión. Se conservaron GH-DEF-01 y las 19 migraciones. La preparación técnica de 0.1.5 queda aprobada. Ver [validación de consistencia durable](REL-02A.14D.2A-cancellation-durability-fix.md).
