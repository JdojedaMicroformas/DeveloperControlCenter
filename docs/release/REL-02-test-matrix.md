# REL-02 — Matriz propuesta de pruebas

**Estado:** matriz de trabajo; resultados iniciales REL-02A.5 añadidos abajo. Jira permanece pendiente.
**Rama base:** feature/REL-02-integrations-certification.
**Nota:** una prueba real solo puede ejecutarse con autorización y credenciales ya configuradas por el usuario en Windows Credential Manager. No copiar secretos a evidencia.

## Jira Cloud

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| J-A01 | Recuperar conexión configurada desde Credential Manager y consultar `/myself` | Real autorizada | Conexión válida y nombre/identidad redactada; ningún token en logs o respuesta UI | APROBADO REAL. DCC devolvió HTTP 200 y `Connected`, con identidad Jira presente y redactada. |
| J-A02 | Credencial inválida o revocada responde 401 | Simulada; real solo si ocurre naturalmente | Error claro, sin reintentos peligrosos ni exposición de header; caché conservada | APROBADO AUTOMATIZADO. Un intento, `InvalidCredentials`, caché y vínculo local conservados. |
| J-A03 | Usuario sin permiso para proyecto/issue responde 403 o alcance vacío | Simulada y real autorizada | Distinguir falta de permisos de datos inexistentes; no borrar asociaciones/caché | APROBADO AUTOMATIZADO. 403 en `/myself` y `/project/search`: un intento y `InsufficientPermissions`. Alcance vacío con HTTP 200: conexión `Connected`, reconciliación exitosa e incidencias previas stale. Ambas rutas conservan la caché y los vínculos locales. |
| J-A04 | Consultar proyectos autorizados e issue permitida | Real autorizada | Clave/estado/proyecto comparados con UI Jira, evidencia redactada | Lectura real APROBADA. Incidencia y proyecto corroborados mediante DCC. El usuario reportó éxito tras la solicitud de cotejo manual. |
| J-A05 | Buscar varias páginas con `nextPageToken` | HTTP simulado; real si hay volumen suficiente | Todas las páginas sin duplicados, cursor final y orden consistente | APROBADO AUTOMATIZADO para dos páginas, traslado del cursor y recuperación sin duplicados tras un fallo en la segunda página. Paginación real pendiente. |
| J-A06 | Rate limit 429 y `Retry-After` | HTTP simulado; real solo si Jira lo devuelve | Espera acotada; estado RateLimited y caché legible | APROBADO AUTOMATIZADO. 429 transitorio recuperado. 429 persistente limitado a cuatro intentos, espera indicada respetada y próximo intento programado con el encabezado final. |
| J-A07 | Sin red/timeout después de una sincronización válida | HTTP simulado más reinicio SQLite | Datos previos disponibles offline y marcados desactualizados | APROBADO AUTOMATIZADO. Fallo de red y timeout de `HttpClient` llevan a `Offline` y conservan la caché stale. El timeout programa el próximo intento a cinco minutos. Recuperación y reapertura de SQLite cubiertas. |

### REL-02B — Regresión simulada de Jira

23/23 pruebas focales en Release, ocho unitarias y quince de integración. Las pruebas ejecutan el cliente Jira con un transporte HTTP simulado a través de la API local sobre SQLite temporal. Con 401, 403, 429 persistente, 503 en la segunda página y timeout, se conservan la caché, los vínculos y las fechas de última sincronización exitosa y completa. El 503 permite persistir la primera página y conserva el contenido anterior de la segunda. El alcance vacío devuelve cero proyectos e incidencias, actualiza las fechas de reconciliación y conserva la caché anterior con incidencias stale. La recuperación conserva las identidades, refresca las incidencias y evita duplicados. Se verificó que la respuesta local de error omita el token sintético y el cuerpo remoto.

### REL-02B — Lectura real en Jira Cloud

El 8 de diciembre de 2026, hora de Ciudad de México, DCC Personal 0.1.6 validó la conexión con token de usuario con scopes, importó la incidencia autorizada y confirmó su proyecto. El usuario reportó éxito tras la solicitud de cotejo manual. Con conexiones externas bloqueadas durante la comprobación, el reinicio recuperó una sola incidencia con el mismo identificador. El puerto y el lock se liberaron, con integridad SQLite correcta y cero errores FK. **Certificación completada para el alcance Personal autorizado.** Ver [evidencia y alcance](../verification/REL-02B-jira-live-certification.md).

## GitHub App

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| G-A01 | Recuperar App/Installation y clave protegida desde Credential Manager; obtener token de instalación en memoria | Real autorizada más tests unitarios | Test de acceso correcto; ningún PEM/JWT/token en logs, frontend, DB o informe | Requiere App instalada autorizada |
| G-A02 | Clave incorrecta, JWT inválido o token expirado | Unit/HTTP simulado; real solo si ocurre sin revocación deliberada | Error categorizado; renovación del token cuando aplique; secretos redactados | Automatizable; real opcional |
| G-A03 | Acceder a repositorio privado seleccionado por la instalación | Real autorizada | Repositorio visible por ID estable, sin consultar repos no autorizados | Requiere repo privado de prueba autorizado |
| G-A04 | Repositorio sin acceso devuelve 404/403; instalación sin permiso responde 403 | HTTP simulado y real autorizada si existe un caso seguro | No interpretarlo como eliminación; no borrar caché ni asociaciones | Automatizable; real depende de un repositorio de control |
| G-A05 | Ramas y commits del repositorio autorizado | Real autorizada | Branch/SHA comparados con la UI/API GitHub, contenido mínimo redactado | Requiere repositorio autorizado |
| G-A06 | Pull request abierto/cerrado/merged y reviews | Real si existen; HTTP simulado en los demás estados | Estado y reviews coherentes; ausencia de PR se registra como no aplicable | Requiere PR/reviews existentes para aprobación real |
| G-A07 | Checks, commit statuses y Workflow Runs pending/success/failure | Real si existen; HTTP simulado en los demás estados | SHA asociado al resultado; checks recientes distinguidos de históricos | Requiere CI real con resultados existentes |
| G-A08 | Paginación y rate limit 429/`Retry-After` | HTTP simulado y real si aparece | Páginas sin duplicación; retry acotado y caché disponible | Automatizable; no inducir rate limit real |

## Caché, sincronización y recuperación

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| C-A01 | Sincronización repetida con la misma respuesta | SQLite temporal y HTTP simulado | Upsert idempotente; sin duplicados; asociaciones manuales conservadas | Automatizable |
| C-A02 | Fallo parcial en una página o recurso | HTTP simulado | Retener resultados previos; registrar fuente/alcance incompleto sin falsa ausencia | Automatizable |
| C-A03 | Expiración de frescura y consulta offline | Reloj inyectable, SQLite temporal | Marcar caché vencida; permitir lectura local; no resolver alertas por pérdida de datos | Automatizable |
| C-A04 | Cerrar y reiniciar host sobre SQLite de prueba | Integración con base temporal exclusiva | Identidades y asociaciones recuperadas; integridad y FK correctas | Automatizable |
| C-A05 | Nueva reconciliación tras recuperar conectividad | HTTP simulado; real autorizada opcional | Cursor avanza solo tras persistencia; conflictos/errores no borran cache previa | Automatizable; real opcional |

## Seguridad y permisos mínimos

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| S-A01 | Credential Manager guarda y recupera secretos del usuario actual | Unit/integración aislada; validación manual sin exportar secreto | Se recupera la credencial tras reinicio; en evidencia solo se anota éxito/fallo | Automatizable parcialmente; prueba Windows con credencial autorizada |
| S-A02 | Inspección de logs, errores y UI después de operaciones | Automatizada con canarios sintéticos | Cero canarios de token/PEM/Authorization o cuerpos remotos | Automatizable; nunca usar el secreto real como canario |
| S-A03 | Hosts HTTPS permitidos, redirecciones y destinos | HTTP simulado | Jira/GitHub solo a hosts previstos; HTTPS requerido; redirecciones no seguidas | Automatizable |
| S-A04 | Revisar permiso por endpoint probado | Revisión documental + configuración real de App | Matriz endpoint/permiso mínimo read; permisos no concedidos se marcan no verificados | Documental automatizable parcialmente; requiere inspección autorizada |
| S-A05 | Respuestas 401/403/429 no destruyen datos | HTTP simulado y SQLite temporal | Estado legible, error claro, datos y asociaciones manuales intactos | Automatizable |
| S-A06 | Confirmar ausencia de escrituras de negocio | Revisión de tráfico HTTP simulado/real | Jira solo endpoints de lectura; GitHub solo GET de datos aparte del POST protocolario de token; sin comandos de escritura | Automatizable; real autorizada opcional |

## Reglas para declarar resultados

- **Automatizable:** pruebas unitarias, HTTP simulado, SQLite temporal, reloj controlado y análisis de logs con datos sintéticos.
- **Credencial autorizada requerida:** lectura real Jira `/myself`, proyecto e issue; GitHub App instalada, repositorio privado y recursos reales existentes.
- **Condicional a los datos:** PR, reviews, CI, workflow runs y paginación real. Si el recurso no existe, marcar NO APLICABLE; no sustituirlo por una simulación aprobada.
- **No probar mediante daño deliberado:** no revocar credenciales, cambiar permisos, crear rate limits, modificar proyectos/PR, ni realizar escrituras remotas para generar escenarios.
- Resultado por prueba: APROBADO AUTOMATIZADO, APROBADO REAL, NO APLICABLE, PENDIENTE o BLOQUEADO. Mantener separados resultados reales y simulados.
- Evidencia real: fecha UTC, proveedor, tipo de endpoint, código/categoría, páginas/resultados contados y persistencia. Redactar nombres, IDs sensibles y contenido; no guardar headers ni cuerpos completos.

## REL-02A.13.2 — resultados manuales y brechas de estabilidad

| Escenario | Resultado | Evidencia |
|---|---|---|
| Suite manual normal Windows | APROBADO | TRX completados: Unit 41/41, Launcher 3/3, Integration 125/125, benchmark independiente 1/1; total 170, sin fallos, abortos u omitidas. |
| Benchmark durable simulado 276 repos/8 fallos | APROBADO | 12 corridas SQLite temporales a concurrencia de repos 1/2/3/5; 277 requests y 276 repositorios/804 elementos por ejecución; integridad/FK/contadores verificados. No extrapolar a GitHub real ni a concurrencia HTTP. |
| Backup/migración, fixtures 14/16/17 → 19, WAL e integridad | APROBADO AUTOMATIZADO | Casos existentes aprobados dentro del TRX Integration de 125. SQLite temporal; sin Personal. |
| Crash abrupto A–F del worker GitHub | NO VERIFICADO | La terminación abrupta de host probada en `SqliteSafeStartupTests` trata migraciones, no jobs de sync. Falta harness hijo específico. |
| Cancelación en 13 ventanas | PARCIAL / NO CERTIFICADO | Hay cancelación selectiva cooperativa y tests del token HTTP; faltan barreras deterministas completas en cada ventana y carreras/shutdown abrupto. |
| React Doctor | PENDIENTE AUXILIAR | Último bloqueo documentado: resolución DNS `ENOTFOUND`; no es evidencia de fallo funcional. |

Dictamen acumulado de REL-02A.13.2: **PARCIAL** hasta completar pruebas de crash de worker y matriz determinista de cancelación. Ver `docs/verification/REL-02A.13.2-github-final-certification.md`.

### REL-02A.13.2A — recuperación abrupta del worker (2026-11-25)

| ID | Escenario | Estado | Evidencia |
|---|---|---|---|
| CRASH-01 | Job commitado a SQLite antes de enqueue; matar proceso hijo | APROBADO AUTOMATIZADO | Job reconciliado `Interrupted`, sin sync automática ni job huérfano. |
| CRASH-02 | Job aceptado/en canal mientras reader está detenido | APROBADO AUTOMATIZADO | Reinicio reconcilia job `Interrupted`, no lo reanuda. |
| CRASH-03 | Respuesta repo recibida antes de persistir; matar worker | APROBADO AUTOMATIZADO | Se conserva caché anterior y timestamp de éxito; no hay requests posteriores al restart. |
| CRASH-04 | Kill durante escritura con transacción SQLite abierta | APROBADO AUTOMATIZADO | Interceptor señaló solo con `DbCommand.Transaction != null`; integrity `ok`, FK vacías y sin cambios parciales al reiniciar. |
| CRASH-05 | Items/run persistidos antes del estado terminal del job | APROBADO AUTOMATIZADO | Restart reconcilia job `Succeeded`; items sin duplicar, sin nueva llamada remota. |
| CRASH-06 | `CancelRequested` confirmado antes de señalizar token; kill | APROBADO AUTOMATIZADO | Restart `Interrupted`; caché/fecha exitosa preservadas, sin retry automático. |
| Regresión acumulada .NET sin benchmark durable | NO VERIFICADO | VSTest handshake testhost expiró en 90 s en UnitTests, IntegrationTests y Launcher.Tests; TRX total 0, no assertions ejecutadas. |
| Benchmark durable | NO REPETIDO | Se mantiene evidencia A.13.2; fuera de esta actividad por instrucción. |
| Cancelación determinista 13 ventanas | PENDIENTE REL-02A.13.2B | A.13.2A no la implementa. |

Prueba focal `WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry`: 6/6; build Release: aprobado, 0 warnings/errors. Dictamen A.13.2A: **PARCIAL**, porque la suite acumulada no concluyó en este runner. Ver `docs/verification/REL-02A.13.2A-github-worker-crash-recovery.md`.

### REL-02A.13.2B — cancelación del worker (2026-11-25)

| ID | Escenario | Estado | Evidencia |
|---|---|---|---|
| CANCEL-01 | Cancelar job Queued antes de lectura | APROBADO AUTOMATIZADO | Barrera del worker; terminal Cancelled y cero solicitudes remotas. |
| CANCEL-02 | Cancelar adquisición de credencial | APROBADO AUTOMATIZADO | FakeKeyStore bloqueable; cancelación propagada y cero solicitudes remotas. |
| CANCEL-03 | Cancelar espera del semáforo HTTP | APROBADO AUTOMATIZADO | Permiso global reutilizable por llamada posterior. |
| CANCEL-04 | Cancelar solicitud HTTP | APROBADO AUTOMATIZADO | Un único intento; se libera permiso. |
| CANCEL-05 | Cancelar lectura del cuerpo HTTP | APROBADO AUTOMATIZADO | Contenido simulado bloqueado; llamada posterior termina correctamente. |
| CANCEL-06 | Cancelar paginación | APROBADO EN CLIENTE | No se solicita página posterior a la cancelación; caché no conectada a esta barrera. |
| CANCEL-07 | Cancelar backoff | APROBADO AUTOMATIZADO | Timer virtual; no hay reintento adicional. |
| CANCEL-08 | Cancelar espera rate limit | APROBADO AUTOMATIZADO | 429 simulado y timer virtual; no hay solicitud posterior. |
| CANCEL-09 | Cancelar espera del escritor SQLite | NO VERIFICADO | No se ejerció contención real del escritor coordinado. |
| CANCEL-10 | Cancelar dentro de transacción SQLite | NO VERIFICADO | Pruebas crash existentes son abruptas; intento de shutdown transaccional no alcanzó certificación de reinicio. |
| CANCEL-11 | Cancelación tras procesamiento parcial | APROBADO AUTOMATIZADO | Test existente reejecutado; caché previa stale y run Cancelled. |
| CANCEL-12 | Apagado ordenado durante sync | NO VERIFICADO | Exploración aislada con errores de ciclo de vida/reinicio; launcher visual no evaluado en esta actividad. |
| CANCEL-13 | Carrera cancelación/finalización | APROBADO TRAS CORRECCIÓN | Cancelación tardía después del run terminal responde HTTP 409; job conserva Succeeded. |
| Ejecución focal | Pruebas seleccionadas | APROBADO | 10/10; nueve nuevas y una reutilizada; no se ejecutó suite completa ni benchmark. |

Dictamen A.13.2B: **PARCIAL** hasta validar CANCEL-09, CANCEL-10 y CANCEL-12. Ver `docs/verification/REL-02A.13.2B-github-cancellation-certification.md`.

## Resultados REL-02A.5 — 2026-11-24

Estos resultados describen la única instalación configurada y autorizada en la base Personal. No se publican nombres, propietarios ni IDs de repositorio.

| ID | Resultado REL-02A.5 | Evidencia y observaciones |
|---|---|---|
| G-A01 | APROBADO REAL | `Test access` autenticó la GitHub App; estado `Connected`, una instalación y un repositorio listado. El flujo de DCC leyó la clave desde Credential Manager, generó JWT y obtuvo token de instalación en memoria. |
| G-A02 | APROBADO AUTOMATIZADO / NO VERIFICADO REAL | Las pruebas aisladas cubren JWT/clave inválida, renovación, token rechazado y credencial ausente. No se invalidó la credencial real ni se expiró un token real. |
| G-A03 | NO VERIFICADO | La instalación devolvió un repositorio público y cero privados. No había repositorio privado autorizado en el conjunto visible para probar. |
| G-A04 | APROBADO AUTOMATIZADO / NO VERIFICADO REAL | Los casos simulados de falta de permisos y errores están cubiertos. En vivo no se provocaron 403/404 ni se consultó un repositorio sin acceso. |
| G-A05 | APROBADO REAL | La sincronización persistió una rama y tres commits del repositorio autorizado. |
| G-A06 | NO VERIFICADO | La consulta real de PR no produjo registros; no había PR para comprobar estados ni reviews. No se fabricaron datos remotos. |
| G-A07 | NO VERIFICADO | La caché no contenía statuses, Check Runs ni Workflow Runs. Los endpoints de checks/statuses se consultaron durante sync, pero no había resultados reales que validar. |
| G-A08 | APROBADO AUTOMATIZADO / NO VERIFICADO REAL | La suite simulada valida paginación y 429 acotado. En vivo no apareció página siguiente ni rate limit; no se provocó uno. |
| C-A01 | APROBADO REAL | Dos sincronizaciones: 1 repositorio/4 elementos en ambas; 1 rama y 3 commits; mismos IDs estables y cero duplicados. Duraciones 14.72 s y 3.22 s. |
| C-A02 | APROBADO AUTOMATIZADO | `PartialRepositoryFailurePreservesPreviousSuccessfulSyncTimestampAndCache` aprobada con remoto falso y SQLite temporal. |
| C-A03 | PARCIAL | La caché local se leyó tras reiniciar; no se desconectó la red ni se provocó fallo real. REL-02A documenta que no hay TTL de caché configurado. |
| C-A04 | APROBADO REAL | Cierre normal de la primera instancia, reinicio de 0.1.2 y recuperación de 1 repositorio/4 elementos, estado `Connected`, misma fecha de sync y sin duplicados. |
| C-A05 | APROBADO REAL / PARCIAL | La segunda sincronización exitosa reconcilió el mismo conjunto. No se probó recuperación real después de una desconexión previa. |
| S-A01 | APROBADO REAL | La autenticación tuvo éxito con la entrada existente de Credential Manager. Se verificó su presencia sin exportar ni mostrar el valor. |
| S-A02 | APROBADO REAL | Cero patrones de JWT/PAT/PEM en respuestas locales escaneadas, log de inicio o snapshot SQLite. El DTO y el esquema no contienen campos de credencial; snapshot en memoria. |
| S-A03 | APROBADO POR CÓDIGO + CONECTIVIDAD REAL | Cliente restringido a HTTPS `api.github.com`, redirecciones HTTP deshabilitadas y URLs siguientes validadas. La consulta real completó correctamente. No se capturó tráfico TLS. |
| S-A04 | NO VERIFICADO | No se inspeccionó la pantalla de permisos de la App ni se alteraron permisos. El acceso observado fue de lectura al repositorio público. |
| S-A05 | APROBADO AUTOMATIZADO / NO VERIFICADO REAL | Las pruebas cubren 401/403/429 y retención de caché. Ninguno de esos estados se provocó en la instalación real. |
| S-A06 | APROBADO POR CÓDIGO + OPERACIÓN REAL | Sync usa GET para recursos GitHub y POST solo para emitir el token de instalación; no existen métodos remotos PUT/PATCH/DELETE en el cliente. No se hicieron cambios remotos. |

**Resultado global REL-02A.5: PARCIAL.** La autenticación y sincronización real del repositorio público funcionan; repositorio privado, PR/reviews, CI con resultados, paginación real, exactitud de permisos instalados y recuperación tras caída real siguen sin evidencia. La comprobación visual del navegador tampoco se confirmó; las rutas y el asset React sí respondieron HTTP 200.

## Resultados REL-02A.6 — 2026-11-24

Se comprobó el launcher 0.1.2 activo y se ejecutó Test Access. Como el conector conserva el token de instalación en memoria hasta cinco minutos antes de expirar, se cerró la instancia y se reinició para descartar un token anterior. Test Access con el proceso nuevo volvió a devolver un repositorio público y ningún privado. El usuario también confirmó visualmente que la pantalla muestra solo el público. Una snapshot SQLite en memoria confirmó integridad `ok`, 0 FK y 14 migraciones. No se ejecutó otra sincronización ni se consultó un destino fuera de la lista autorizada.

| Capacidad | Estado REL-02A.6 | Evidencia |
|---|---|---|
| Instancia 0.1.2 y `/health` | APROBADO REAL | PID 19576 cerrado manualmente; nuevo PID 56864 en loopback y HTTP 200. |
| Test Access / credencial | APROBADO REAL | En proceso nuevo: `Connected`, una instalación, un repositorio; 12.29 s. No se mostró la credencial. |
| Repositorio privado autorizado | NO VERIFICADO | Con token nuevo, la lista aún contiene 1 repositorio público y 0 privados. No puede determinarse si falta seleccionarlo en esta instalación o si DCC tiene otra instalación configurada. |
| Sync privada, ramas, commits, PR/reviews y CI | NO VERIFICADO | No se ejecutó Sync porque el repositorio privado no aparecía en la lista autorizada. No se inventaron datos ni se consultaron repositorios fuera de esa lista. |
| Permisos efectivos | NO VERIFICADO | DCC no expone en su vista local el detalle de permisos concedidos. No se modificaron permisos ni se usó un endpoint adicional fuera del flujo implementado. |
| Idempotencia, cache y persistencia | APROBADO previamente en REL-02A.5 | No se repitieron: dos syncs reales y recuperación de caché tras reinicio ya quedaron documentados. A.6 confirmó `Connected`, una caché pública y ninguna privada; la snapshot posterior a Test Access validó SQLite (`ok`, 0 FK, 14 migraciones). |

**Dictamen consolidado REL-02A: PARCIAL.** La autenticación, lectura/sincronización pública, idempotencia y persistencia continúan aprobadas. Tras reiniciar y obtener un token nuevo, Test Access sigue sin listar el privado. El usuario confirmó visualmente que DCC muestra solo el repositorio público. A.5 mantiene como no verificadas PR/reviews/CI reales, paginación real y permisos efectivos.

## Resultados REL-02A.8 — 2026-11-24

| Capacidad | Estado | Evidencia resumida |
|---|---|---|
| Respaldo Personal previo | APROBADO | SQLite Online Backup API; integridad `ok`, 0 FK, 14 migraciones; SHA-256 consignado en el informe A.8. |
| Test Access corporativo | APROBADO REAL | HTTP 200, `Connected`, 275 repositorios iniciales; secreto de Credential Manager no expuesto. |
| Repositorios autorizados | APROBADO REAL | Test Access: 0 públicos y 275 privados. Dos syncs reportaron 275 y 276; caché final: 276 privados; no se registran nombres ni IDs. |
| Paginación del inventario de instalación | APROBADO REAL CON ALCANCE | El resultado de 275 repositorios con `per_page=100` evidencia varias páginas; conteo exacto de páginas no capturado. |
| Separación de instalaciones | APROBADO para caché / PARCIAL para autenticación independiente | Snapshot SQLite: dos identidades distintas; instalación corporativa 276 repos/5,409 items y otra instalación 1 repo/4 items. La otra credencial no se probó de nuevo. |
| Sync real y recursos | PARCIAL | Dos syncs autorizados HTTP 200; datos reales para 276 repos, 5,409 items; 8 repositorios stale; ambos `IsStale=true`, sin `LastSuccessfulSyncAtUtc`. |
| Idempotencia | APROBADO sin duplicados | Cero claves duplicadas tras segunda sync; total aumentó +6 (5 ramas y 1 commit) y repositorios +1 entre snapshots, cambio de origen no atribuible. |
| Permisos efectivos | NO VERIFICADO | El flujo no expone detalle de permisos concedidos. |
| Revisión visual | APROBADA MANUAL CON ALCANCE | El usuario confirmó que la sección GitHub coincide con lo observado tras reiniciar; sin nombres/capturas. Codex no automatizó navegador. |
| Persistencia tras reinicio | APROBADO | Cierre desde bandeja confirmado, lock/puerto liberados; al reabrir se recuperaron 2 instalaciones y caché corporativa 276 repos/5,409 items, 8 stale. Snapshot posterior: `integrity_check=ok`, 0 FK, 14 migraciones. |

**Resultado REL-02A.8: PARCIAL.** El usuario autorizó el sync global después de conocer su alcance; ambos recorridos quedaron parciales con ocho repositorios stale. La caché persistió tras reiniciar y respondió por API; SQLite se mantuvo íntegra. La UI fue confirmada manualmente por el usuario. Los permisos efectivos siguen sin verificar. Ver `docs/verification/REL-02A.8-github-organization-certification.md`.

## REL-02A.13 — Optimización de sincronización local

| Escenario | Tipo | Estado | Evidencia |
|---|---|---|---|
| HTTP 202 y job consultable | API simulada + SQLite temporal | APROBADO | Run persistido y estado terminal consultable con GitHub simulado. |
| Concurrencia de repositorios 1/2/3/5 | Simulador remoto, 276 repos y 3 repeticiones por nivel | APROBADO | Medianas 3541/2232/1496/914 ms; máximos observados iguales al límite. No incluye persistencia end-to-end. |
| Límite HTTP global entre instalaciones | Handler HTTP simulado | APROBADO | Seis instalaciones concurrentes; máximo 2 requests con cap configurado en 2. |
| Cancelación de job | Contrato y prueba | PARCIAL | Endpoint y propagación de token implementados; falta certificar cancelación en todas las ventanas de retry/rate limit y cierre abrupto. |
| Rate-limit compartido | Código + regresión simulada | PARCIAL | Retry-After/reset y pausa por instalación; no segmentada por recurso y no se probó pausa larga con cancelación. |
| Cola persistente ante cierre inesperado | Automatizable | PENDIENTE | El job queued no se almacena en SQLite antes de comenzar. |
| GitHub real | No se ejecuta en A.13 | NO VERIFICADO | No hubo llamadas reales ni modificaciones de credenciales/permisos. |

**Dictamen REL-02A.13: PARCIAL.** Ver el informe de verificación; el benchmark no representa latencias de GitHub ni tiempos de sincronización completa con SQLite.

## Resultados REL-02A.13.1 — Durabilidad de sincronización

| Escenario | Tipo | Estado | Evidencia |
|---|---|---|---|
| Persistir antes de HTTP 202, idempotencia y reinicio de Queued | Integración HTTP + SQLite temporal | APROBADO | `DurableJobAdmissionIsIdempotentAndRestartReconcilesQueuedScopeWithoutExecutingIt`, 1/1 ejecutada en 2026-11-24; sin llamadas remotas reales. |
| Contrato HTTP asíncrono, progreso y cancelación consultables | Integración HTTP + SQLite temporal | APROBADO | `BackgroundSyncReturnsAcceptedAndExposesQueryableProgressAndCancellation`, 1/1. |
| Reutilización de clave con payload diferente | Integración HTTP | APROBADO | El mismo caso verifica HTTP 409. |
| Benchmark end-to-end 276 repositorios/8 fallos, concurrencia 1/2/3/5, tres repeticiones | API simulada + SQLite independiente | NO VERIFICADO | Prueba agregada; corrida no terminó antes del timeout VSTest. No hay latencias/memoria finales disponibles. |
| Endpoints heredados comparten cola durable | Revisión de código + suite | PARCIAL | Todas las rutas de inicio usan el queue; prueba consolidada posterior no terminó. |
| Cancelación selectiva conservando caché stale | Integración HTTP + SQLite temporal | APROBADO | `CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache`, 1/1, 13 s. No cubre todas las ventanas críticas. |
| Cancelación completa en ventanas críticas | HTTP simulado/proceso aislado | PARCIAL | Faltan escenarios de body/paginación/backoff/rate-limit/persistencia/shutdown y cierres abruptos con proceso hijo. |
| Reconciliación de jobs y runs interrumpidos | Integración + SQLite temporal | PARCIAL | Queued sintético cubierto y aprobado; caídas abruptas por ventana y recuperación global pendientes. |
| Migración incremental desde 17 y acumulada desde 14/16 | SQLite temporal | APROBADO EN PRUEBAS FOCALES | Prueba de preservación con fixtures desde 14, 16, 17 más backup/migración pendiente: 4/4, 38 s. Suite global no completada. No se tocaron bases persistentes. |
| GitHub real/SQLite Personal | Fuera del alcance | NO EJECUTADO | Sin credenciales, llamadas remotas ni acceso a base Personal durante A.13.1. |

**Dictamen REL-02A.13.1: PARCIAL.** Consultar `docs/verification/REL-02A.13.1-github-sync-durability.md`. Las mediciones remotas sintéticas de REL-02A.13 permanecen históricas y no equivalen al benchmark end-to-end requerido aquí.

## Resultados REL-02A.13.2 — Certificación final

| Escenario | Resultado | Evidencia |
|---|---|---|
| Test mínimo UnitTests | NO VERIFICADO (infraestructura runner) | testhost lanzó, pero devolvió `SocketException 10013`; VSTest agotó 90 s y TRX reportó cero casos. |
| Test focal Integration durable | APROBADO | Admisión/idempotencia/reinicio Queued: 1/1, SQLite temporal. |
| Test mínimo Launcher | APROBADO | Diagnóstico de fase de arranque: 1/1. |
| IntegrationTests completa | NO VERIFICADO | El host de pruebas conectó en una corrida pero no hubo resumen; ejecución detenida sin resultado. |
| Benchmark 276 repos/8 fallos | NO VERIFICADO | Blame se bloqueó en `datacollector`; corrida sin blame inició el caso, que permaneció activo más de 10 minutos sin salida. Sin mediciones. |
| Suite completa | NO VERIFICADO | No existe ejecución final de los tres proyectos con resúmenes TRX completos. |
| Cancelación/crash y matriz A–F | PARCIAL | Solo hay escenarios focales/históricos A.13.1; la matriz de 13 ventanas y los cierres abruptos del worker no se completaron. |
| React/build/EF | APROBADO | React build/lint; build Release; no pending EF model changes. React Doctor permanece pendiente por DNS. |

**Dictamen REL-02A.13.2: PARCIAL.** Esperar los resultados de ejecución en PowerShell normal antes de certificar la suite o el benchmark.

## Estado actualizado REL-02A.13.2B — ventanas de cancelación

La matriz CANCEL-01 a CANCEL-13 se ejecutó con GitHub simulado y SQLite temporal. `dotnet test ... --filter "FullyQualifiedName~Cancel|FullyQualifiedName~Cancellation"`: 14/14 aprobadas; la integración del runtime del launcher con un worker activo y un enqueue concurrente rechazado: 1/1 aprobada. No se ejecutó la suite acumulada ni el benchmark.

| Ventanas | Estado | Evidencia |
|---|---|---|
| CANCEL-01/02/11/13 | APROBADO | Cola sin iniciar, lectura de credencial, cancelación selectiva y carrera de finalización; regresión focal actual incluida. |
| CANCEL-03/04/05/06/07/08 | APROBADO | Semáforo HTTP, solicitud/cuerpo, paginación, backoff y espera de rate limit con barreras y token de cancelación; CANCEL-06 no valida la completitud de caché en la misma prueba de transporte. |
| CANCEL-09 | APROBADO | Espera real frente al escritor nativo SQLite con `BEGIN IMMEDIATE`; caché/timestamp conservados, trabajo posterior escribe, integridad/FK correctas. No existe un gate de escritura de aplicación independiente. |
| CANCEL-10 | APROBADO | Transacción de persistencia real pausada antes del commit; cancelación cooperativa revierte item no confirmado, preserva caché previa e integridad, y permite escritura posterior. |
| CANCEL-12 | APROBADO | `LauncherRuntime.StopAsync` con Kestrel loopback y worker activo; un enqueue concurrente se rechaza antes de persistirse; host reiniciado sobre la misma SQLite, job terminal, sin reanudación remota y lock liberado. No es certificación visual de la bandeja. |

**Dictamen focal REL-02A.13.2B: COMPLETO para CANCEL-01 a CANCEL-13.** Esto no modifica el resultado PARCIAL de certificación real GitHub, ni declara completa la suite acumulada o el benchmark.

## REL-02A.13.2C — regresión acumulada final

Ejecución manual en PowerShell normal, commit candidato `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`; SQLite temporal y GitHub simulado. Los TRX registran UnitTests 41/41, Launcher.Tests 4/4 e IntegrationTests 143/143. La suite regular excluyó únicamente `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`; el benchmark se ejecutó aparte y aprobó 1/1. No se agregan resultados históricos al conteo.

| Alcance | Resultado final | Evidencia |
|---|---|---|
| CRASH-01..06 | APROBADO, 6/6 dentro de IntegrationTests | TRX acumulado incluye los seis escenarios `WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry`; integrity/FK y recuperación verificadas por las aserciones. |
| CANCEL-01..13 | APROBADO en la suite acumulada | IntegrationTests incluye los escenarios de cola, credenciales, HTTP, paginación, retry/rate-limit, escritor/commit SQLite, recuperación selectiva y carrera terminal. Launcher.Tests incluye cierre del runtime con worker activo, lock y reinicio. |
| Migración y recuperación SQLite | APROBADO en la suite acumulada | Fixtures 14/16/17, backup WAL, rechazo de esquema más nuevo, fallos de backup/staging/promoción, integrity/FK. No se usó Personal. |
| Benchmark 276/8 | APROBADO funcionalmente; latencia superior a históricos | 12 bases temporales, tres repeticiones por concurrencia, 276 repos, 804 items, 8 fallos, 277 requests por repetición; ver informe 13.2C. |
| Regresión acumulada | APROBADO | 188 pruebas regulares aprobadas y benchmark separado 1/1; cero fallidas, omitidas o abortadas. |

**Dictamen REL-02A.13.2C: COMPLETO para certificación local simulada del motor.** No cambia el estado de la certificación real de GitHub.

## REL-02A.14A — candidato portable 0.1.3

| Escenario | Estado | Evidencia |
|---|---|---|
| Versionado/documentación y procedencia del código | APROBADO | Commit de preparación `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`, hijo de `589ebea6`; el commit funcional certificado `0099f7a4` es ancestro de la fuente. Cambios de empaquetado/documentación y metadata frontend solamente. |
| npm ci desde git archive limpio | BLOQUEADO | Primer staging bajo `.artifacts` rechazó la creación de `node_modules` con `EPERM`; segundo staging en Temp inició npm ci, pero npm terminó `Exit handler never called` (exit 1). La caché verificada tenía 0 paquetes y `Resolve-DnsName registry.npmjs.org` devolvió “Acceso denegado”. |
| React build/lint y dotnet publish para este candidato | NO EJECUTADO | El empaquetador detuvo el proceso en npm ci; no se usaron `node_modules` preexistentes ni `-SkipNpmCi`. |
| ZIP, SHA, manifest e inspección de seguridad | NO GENERADO | No existe `DeveloperControlCenter-win-x64-0.1.3.zip`; no se afirma integridad, contenido ni seguridad de un artefacto inexistente. 0.1.2 no se sobrescribió. |
| npm audit y React Doctor | BLOQUEADO | Infraestructura de registro npm inaccesible; continúan las limitaciones registradas en REL-02A.13.2C. |

**Dictamen REL-02A.14A: BLOQUEADO por restauración npm en el entorno de construcción.** El informe detallado está en `docs/verification/REL-02A.14A-portable-candidate.md`. No equivale a un defecto del código ni a una certificación del paquete; REL-02A.14B no se inició.

### Consolidación manual posterior

La fila bloqueada anterior registra el intento inicial del sandbox y queda superada por la construcción manual limpia en PowerShell normal de Windows. npm ping PONG, `npm ci`, React build/lint y publish win-x64 pasaron; la fuente del paquete coincide byte por byte con un `git archive` independiente del commit `f180adf`. El ZIP 0.1.3 de SHA-256 `756CF6FA…01B1C5CC` pasó extracción, metadatos e inspección de seguridad; npm audit JSON v2 informó cero vulnerabilidades. El manifest original conserva `npmAudit=blocked`, complementado por la auditoría posterior documentada en el informe.

**Dictamen consolidado REL-02A.14A: APTO PARA CERTIFICACIÓN CON RESTRICCIONES.** React Doctor no verificado por ENOTFOUND desde este entorno; el ZIP no se ejecutó. Continúan pendientes GitHub real, certificación visual/runtime 14B, migración Personal y la señal de latencia del benchmark (+20.4% a +56.8%, sin causa demostrada).

## REL-02A.14B — runtime portable 0.1.3

| Escenario | Estado | Evidencia |
|---|---|---|
| Verificación/extracción ZIP 0.1.2 y 0.1.3 | APROBADO | SHA esperados coinciden; 434 y 436 entradas extraídas fuera del repositorio. |
| Arranque HTTP/UI estática de 0.1.2 | APROBADO | `/health`, `/`, JS y `/api/projects/` HTTP 200; binding `127.0.0.1:5191`; cierre normal. |
| Instalación nueva 0.1.3 | APROBADO | Mismos endpoints HTTP 200, proyecto sintético creado, cierre normal con puerto liberado. Conteo de migraciones no consultado. |
| Actualización 0.1.2→0.1.3 | FALLIDO | Startup failure en etapa `SQLite migration promotion`; no se alcanzó readiness. Base, backup y staging quedaron preservados. No repetir hasta diagnosticar en fixture desechable. |
| Integridad/FK y conteos 14/19 | NO VERIFICADO | CLI SQLite no disponible; no se ejecutaron PRAGMA ni se afirma migración completada. |
| Backup/rollback compatible, rechazo 0.1.2, segunda instancia, Host/Origin, inspección visual completa | NO EJECUTADO | Flujo detenido al detectarse fallo de promoción; evidencia insuficiente. |

**Dictamen REL-02A.14B: PARCIAL, con el camino de actualización bloqueado por fallo funcional observado.** Evidencia detallada: `docs/verification/REL-02A.14B-portable-runtime-certification.md`; evidencias locales redactadas bajo `.artifacts/rel-02a-14b/manual-evidence-92eaa3117a3a4281bcb954099164fb85/`. No se cambió el paquete ni se accedió a la base Personal.

## REL-02A.14B.1 — diagnóstico de promoción

| Escenario | Estado | Evidencia |
|---|---|---|
| Preservación del incidente | PARCIAL | Se inventarió la base, backup, staging y sidecars; logs confirman `shutdown-complete` y no hay listener posterior. Restart Manager no se pudo ejecutar desde Codex; todavía no se confirma que ningún otro proceso tenga handles. No se tocaron los archivos. |
| Auditoría del migrador 0.1.3 | APROBADO | Código fuente bajo `src/` igual al commit del paquete; backup online, migración staging, validación y `File.Replace` documentados. `Promotion` agrupa varias operaciones, causa concreta no identificada. |
| Inspección SQLite original | NO EJECUTADO | Se prohíbe abrir la DB original; no hay integridad/FK/migraciones verificadas para incidente. Se preparó inspección de copias con Microsoft.Data.Sqlite. |
| Reproducción con fixture 0.1.2→0.1.3 | PARCIAL | Fixture 0.1.2 creada/cerrada; Microsoft.Data.Sqlite pasó las aserciones de integrity/FK/14 migraciones. Harness falló con `TypeLoadException` al buscar `SqliteDatabaseBackup` en el ensamblado API, antes de backup o migración. Corregido para cargar Infrastructure; build Release 0 warnings/errors. Aún no se reprodujo Promotion. |
| Error secundario de shutdown | POSIBLE, NO CONFIRMADO | El `StopAsync` de GitHubSyncJobQueue consulta `GitHubSyncJobs`, tabla agregada después del esquema de 0.1.2; puede explicar el `SqliteException` secundario. Falta stack/código. |

**Dictamen REL-02A.14B.1: PARCIAL; causa raíz sin demostrar.** Ver `docs/verification/REL-02A.14B.1-migration-promotion-diagnostic.md`. No se corrigió código ni se reintentó el upgrade sobre el incidente. Requiere una nueva corrida con fixture GUID y el harness corregido antes de continuar.

### Actualización de diagnóstico controlado — 26/11/2026

La corrida manual del harness corregido reprodujo el bloqueo en una fixture nueva 0.1.2 y una copia Online Backup. La fuente y el objetivo conservaron 14 migraciones; el staging alcanzó 19. Las tres bases inspeccionadas devolvieron `integrity_check=ok`, cero violaciones FK y un proyecto. El inicializador de 0.1.3 falló antes de `File.Replace` con `System.IO.IOException` porque el guardia rechaza la mera existencia de `-wal`/`-shm`; en la copia había WAL de 0 bytes y SHM de 32,768 bytes después de terminar el trabajo SQLite. Evidencia local preservada en `.artifacts/rel-02a-14b/diagnostic-evidence-36a33c8b690e47e6a8c1543aec4437d2/promotion-harness.log`.

| ID | Escenario | Estado actualizado | Evidencia / límite |
|---|---|---|---|
| MIG-PROMO-01 | Actualizar fixture 0.1.2 con el inicializador empaquetado 0.1.3 | **FALLIDO — causa reproducida** | Falla en guard de sidecars antes de `File.Replace`; error y hashes en informe REL-02A.14B.1. No es una prueba sobre Personal ni sobre la SQLite del incidente. |
| MIG-PROMO-02 | Integridad, FK y conservación en fuente, Online Backup y staging | **APROBADO en fixture** | Fuente/copia: 14 migraciones; staging: 19; integrity `ok`, FK vacío, 1 proyecto en cada una. El staging no se promovió. |
| MIG-PROMO-03 | Excepción secundaria de apagado del host tras fallo de startup | **NO VERIFICADO** | No se usó el host completo en el harness; la hipótesis de `GitHubSyncJobQueue.StopAsync` no se confirmó. |
| MIG-PROMO-04 | Promoción Windows real y recuperación tras reinicio del paquete actualizado | **NO VERIFICADO** | `File.Replace` no fue alcanzado. No continuar la certificación de actualización hasta aprobar una corrección y regresión Windows. |

**Dictamen actualizado REL-02A.14B.1: PARCIAL.** Se confirmó el motivo del rechazo de promoción en una reproducción controlada; el defecto funcional sigue pendiente de autorización/corrección. La excepción interna exacta de la corrida original no estaba retenida por el log y no se atribuye como idéntica sin esa evidencia.

## REL-02A.14B.2 — corrección de promoción SQLite

**Dictamen: COMPLETO para la corrección técnica y regresión local.** No se ejecutó la suite acumulada completa ni benchmark, según alcance; tampoco se generó ZIP nuevo.

| Escenario | Estado | Evidencia |
|---|---|---|
| PROM-01 base anterior, 14→19, conservación | APROBADO | Prueba de migración staged con proyecto y relaciones conservadas. |
| PROM-02 WAL vacío + SHM presente | APROBADO | Observado en staging generado por SQLite antes de preparación; checkpoint/journal DELETE y exclusividad pasaron, promoción real completada sin borrar sidecars a mano. |
| PROM-03 cambios confirmados en WAL | APROBADO | Registro confirmado legible tras promoción; integrity/FK y migraciones correctas. |
| PROM-04/05 conexión/writer activo y checkpoint busy | APROBADO | Bloqueo seguro y preservación de fuente, backup y staging; reintento después de liberar conexión correcto. |
| PROM-06 pooling / base separada | APROBADO | Conexión de otra SQLite continúa operativa; se quitó `ClearAllPools` global en migración/backup. |
| PROM-07 fallo real de File.Replace | APROBADO | Handle de Windows bloquea reemplazo; fuente 2 migraciones, backup 2 y staging validado en 19 permanecen. |
| PROM-08 validación posterior fallida | APROBADO | Corrupción sintética posreplace detectada; backup conservado, sin rollback automático. |
| PROM-09 reinicio tras fallo | APROBADO | Fixtures recuperables y host reiniciado; tests controlados. |
| PROM-10 apagado sin readiness | APROBADO con límite | Queue no consulta tablas de durabilidad sobre esquema 14. El stack original del incidente no fue retenido, por lo que su excepción exacta no se reconstruyó. |
| PROM-11 esquemas 14/16/17 | APROBADO | Migraciones a 19 con conservación de relaciones. |
| PROM-12 interrupción abrupta | APROBADO | Child process terminado en fases de backup, migración, staging, promoción y validación; reinicio recuperable. |

Pruebas finales: `SqliteSafeStartupTests` 38/38; GitHubMigrationTests + SqliteIsolationTests 7/7; Launcher.Tests 4/4. Build Release de solución aprobado con 0 warnings/0 errors; EF model check sin cambios pendientes (dotnet-ef 10.0.9 vs runtime 10.0.13, advertencia informativa). No hubo acceso a SQLite Personal ni a evidencias de incidentes.

Se documentó en `docs/verification/REL-02A.14B.2-migration-promotion-fix.md` y ADR-0008. La certificación de distribución portable después de la corrección queda pendiente para un incremento autorizado posterior.

## REL-02A.14B.3 — regresión acumulada de la corrección SQLite

| Escenario | Estado | Evidencia |
|---|---|---|
| UnitTests | APROBADO | 41/41 en PowerShell normal, exit code 0. TRX: `.artifacts/rel-02a-14b-3/test-results/UnitTests-manual.trx`. |
| Launcher.Tests | APROBADO | 4/4, exit code 0. TRX: `.artifacts/rel-02a-14b-3/test-results/Launcher.Tests.trx`. |
| IntegrationTests | APROBADO | 151/151 en PowerShell normal, exit code 0. Se excluyó únicamente `Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency`; el benchmark sintético quedó incluido. TRX: `.artifacts/rel-02a-14b-3/manual/integration-manual.trx`. |
| Suite acumulada | APROBADO | 196/196; conteo suma solo las tres suites completas. No suma de nuevo el caso de cancelación aislado. |
| Intermitencia de cancelación con escritor SQLite | RIESGO RESIDUAL | Ejecución inicial: 150/151, HTTP 409; repetición aislada en el agente: timeout. Caso aislado manual 1/1 y suite manual 151/151 aprobaron. Causa no atribuida definitivamente. Evidencia manual y logs diagnósticos en `.artifacts/rel-02a-14b-3/manual/`. |
| SQLite promotion, WAL, backups, migraciones y recuperación | APROBADO | 38 `SqliteSafeStartupTests`, 2 `GitHubMigrationTests`, 5 `SqliteIsolationTests`, 6 escenarios de terminación abrupta; incluidos en IntegrationTests. 19 migraciones enumeradas y EF model check sin cambios pendientes. |
| Build Release, React build/lint, diff check | APROBADO | Build directo 0 warnings/0 errors; npm build y lint aprobados; `git diff --check` limpio. Ver informe 14B.3 para discrepancia de intentos de build y versión EF Tools. |
| Dependencias y seguridad de datos | APROBADO | No cambió el grafo npm respecto a 0.1.3; no se añadieron migraciones. Fixtures temporales; SQLite Personal y bases originales del incidente no utilizadas. |

**Dictamen REL-02A.14B.3: COMPLETO. APTO PARA GENERAR CANDIDATO PORTABLE 0.1.4.** Este dictamen aprueba la generación del candidato, no la certificación o publicación del ZIP. Informe: `docs/verification/REL-02A.14B.3-migration-fix-regression.md`.

## REL-02A.14B.4 — candidato portable 0.1.4

| Escenario | Estado | Evidencia |
|---|---|---|
| Candidato reproducible desde snapshot limpio | APROBADO | Commit fuente `1e8f55d41034b2b68602e92d3248530d9b45c481`; `npm ci`, React build/lint, restore y publish self-contained win-x64 exit 0. `package-lock.json` intacto. |
| npm audit | APROBADO | Exit 0; 0 vulnerabilidades de todos los niveles; 97 dependencias del reporte y 98 entradas del lock incluyendo raíz. Evidencia JSON y hash registrados en manifest externo. |
| NuGet audit | APROBADO | Exit 0; ocho proyectos con transitive, fuente nuget.org, cero vulnerabilidades reportadas. El grafo de cinco proyectos publish no añadió IDs de paquete exclusivos en el target win-x64. |
| ZIP, manifest y contenido | APROBADO estáticamente | 436 entradas; 66,073,705 bytes; SHA-256 `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`; versión 0.1.4.0 y runtime 10.0.13. Sin archivos prohibidos ni coincidencias de secretos; ZIP no ejecutado. |
| Versiones anteriores | APROBADO | ZIP 0.1.2 y 0.1.3 conservan sus SHA certificados. |
| React Doctor | BLOQUEADO | Estado real conservado por conectividad al registro npm. |
| Ejecución del launcher portable | PENDIENTE | No se ejecutó; requiere certificación portable posterior. |
| Riesgos funcionales conocidos | REGISTRADOS | Cancelación SQLite intermitente sin causa demostrada; benchmark durable por encima de referencia; certificación corporativa GitHub pendiente. |

**Dictamen REL-02A.14B.4: COMPLETO. APTO PARA CERTIFICACIÓN PORTABLE 0.1.4.** No equivale a certificación funcional del launcher ni a aprobación de distribución definitiva. Informe: `docs/verification/REL-02A.14B.4-portable-candidate.md`.

## REL-02A.14B.5 — runtime portable 0.1.4

| Escenario | Estado | Evidencia |
|---|---|---|
| Preflight: rama, limpieza, hashes y extracción | APROBADO | HEAD inicial `8ed85fd`; hashes 0.1.2 y 0.1.4 coinciden con los autorizados; ambos ZIP extraídos fuera de la instalación. No había instancia Personal ni listener 5191 al inicio. |
| PORT-01 SQLite nueva | PARCIAL | Ejecutable 0.1.4 del ZIP creó la SQLite temporal. Diagnóstico de runtime reportó `hostReady=true`, listener `127.0.0.1:5191` y lock adquirido. Microsoft.Data.Sqlite en modo lectura: integrity `ok`, FK 0, 19 migraciones, 0 proyectos. El HTTP externo no pudo comprobarse desde esta sesión. |
| HTTP real del ZIP 0.1.2 | APROBADO | PowerShell normal: `/health`, `/`, asset JS y `/api/projects/` HTTP 200; POST proyecto HTTP 201; Exit normal, `shutdown-complete`, puerto y lock liberados. |
| PORT-02 persistencia | PARCIAL | Seed creó ID `7d938545-610b-4dc1-b106-8408646709d1`; la reinicialización 0.1.2 y recuperación tras reinicio aún no se ejecutaron. |
| PORT-03 seed/backup 14 | PARCIAL | 14 migraciones, integrity `ok`, FK 0 y un proyecto confirmados con Microsoft.Data.Sqlite helper de solo lectura. El helper generó además una copia online independiente con integridad/FK y el mismo ID; hash de esa copia `3E3B0B2949E8F814C7F1624196825FF086874FDD9181E0120167C17D09FB96C9`. Aún falta el backup producido dentro del runner y el upgrade 0.1.4. |
| PORT-01/PORT-03 migración y promoción 0.1.4 | PENDIENTE | El primer runner se detuvo en su verificador PowerShell después del seed; no llegó a iniciar 0.1.4. El verificador fue corregido para .NET helper aislado. |
| PORT-03B/PORT-04/PORT-05/PORT-06 | NO EJECUTADO / NO CERTIFICADO | Sidecars/upgrade fixture, compatibilidad/rollback, Host/Origin/segunda instancia y revisión visual pendientes. |
| Repetición con seed reutilizable | PREPARADA | `.artifacts/rel-02a-14b-5/Run-PortableCertification.ps1`; recibe `-ExistingSeedDatabasePath` para clonar el fixture anterior mediante Online Backup sin modificarlo ni repetir el seed. Evidencia local en `.artifacts/rel-02a-14b-5/evidence/agent-session/`. |

**Dictamen REL-02A.14B.5: PARCIAL.** No apto todavía para actualizar la instalación Personal. Informe: `docs/verification/REL-02A.14B.5-portable-runtime-certification.md`.

### Evidencia manual adicional — 27/11/2026

El runner PowerShell normal completó la instalación limpia 0.1.4, reapertura y actualización del fixture 0.1.2→0.1.4. Verificó HTTP 200 en `/health`, `/`, JavaScript y `/api/projects/`; persistencia de los IDs sintéticos; esquema de 14 a 19 migraciones; `integrity_check=ok`, `foreign_key_check=0`; y cierre por Exit con `shutdown-complete`, puerto y lock liberados. El Online Backup API produjo una copia aislada validada (hash `3E3B0B2949E8F814C7F1624196825FF086874FDD9181E0120167C17D09FB96C9`). ZIP hashes 0.1.2 y 0.1.4 volvieron a coincidir con los certificados.

Evidencia: `.artifacts/rel-02a-14b-5/evidence-2f40ef7a6e924b4495113feb286c9f36/summary.json` y `launcher-startup.jsonl`. No se usó SQLite Personal. Continúan NO VERIFICADOS PORT-03B (caso específico de WAL/SHM), PORT-04 (rechazo de esquema más nuevo y reversión compatible), PORT-05 (Host/Origin y segunda instancia) y PORT-06 (inspección visual completa); el dictamen global de 14B.5 permanece PARCIAL.

### Cierre final REL-02A.14B.5 — 27/11/2026

La declaración parcial anterior es una fotografía histórica y queda supersedida por la ejecución manual final, corrida `da2804ea103e494ba9c0215b54b2fcac`, documentada en `docs/verification/REL-02A.14B.5-portable-runtime-certification.md`. El resumen archivado registra 22 verificaciones: 21 `PASS`, una `USER_CONFIRMED` para la inspección visual manual del usuario y cero fallidas.

| Escenario | Estado final | Evidencia resumida |
|---|---|---|
| PORT-03B WAL vacío con SHM y transacción confirmada pendiente en WAL | APROBADO | Ambos fixtures SQLite aislados pasaron por promoción 0.1.4, readiness loopback, retención de proyecto, 19 migraciones, integridad `ok`, FK 0 y cierre normal. Para el fixture WAL vacío el helper informó checkpoint `busy=0`, frames `0/0`; para WAL confirmado no se ejecutó checkpoint antes de DCC. |
| PORT-04A esquema más nuevo | APROBADO | 0.1.2 falló cerrado antes de readiness al detectar 19 migraciones; datos/fingerprint, integrity y FK se conservaron; sin restauración automática. |
| PORT-04B copia compatible | APROBADO | Backup/copia independiente con hashes coincidentes, 14 migraciones e integridad/FK válidos; 0.1.2 inició y conservó el ID sintético. |
| PORT-05 seguridad local y segunda instancia | APROBADO | Host no autorizado 400, Origin no autorizado 403 sin cambio de datos, ruta HTTP de shutdown 405; segundo launcher no desplazó al primario. Exit liberó puerto y lock. |
| PORT-06 revisión visual | APROBADO por confirmación manual | El usuario confirmó revisión de módulos, navegación, estados vacíos, consola, bandeja y opción Open sin errores críticos. No se conserva captura ni exportación de consola. |

Los ZIP probados conservaron los SHA autorizados: 0.1.2 `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`; 0.1.4 `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`. Las bases fueron exclusivas bajo `%TEMP%`; no se accedió a SQLite Personal ni a credenciales o servicios remotos.

**Dictamen final REL-02A.14B.5: COMPLETO.** La certificación portable 0.1.4 está completa para los escenarios definidos; esto no inicia ni autoriza una actualización de la instalación Personal. Riesgos residuales: falta de captura visual adjunta, React Doctor previamente bloqueado por DNS, intermitencia histórica de cancelación SQLite sin causa demostrada, riesgo de rendimiento del benchmark y certificación corporativa GitHub pendiente.

## REL-02A.14C — actualización Personal a 0.1.4 (2026-11-27)

| Escenario | Estado | Evidencia |
|---|---|---|
| Preflight de instancia, puerto, perfil y ruta Personal | APROBADO | No había launcher/listener; variables de proceso configuradas solo para 0.1.4 apuntaron a la base Personal certificada. Se preservó la instalación 0.1.2. |
| Respaldo SQLite consistente antes de migrar | APROBADO | Online Backup API; 3,330,048 bytes, SHA-256 registrado en el informe; integrity `ok`, FK 0, 14 migraciones, huella lógica coincidente. El respaldo interno de migración tuvo hash y contenido lógico iguales. |
| Inicio publicado 0.1.4 y React/API local | APROBADO | Dos arranques del ejecutable extraído; loopback 5191, `/health`, `/` y asset JS HTTP 200. |
| Migración Personal 14→19 y conservación de datos | APROBADO | SQLite read-only después de cada cierre: integrity `ok`, FK 0, 19 migraciones/61 tablas, 2 instalaciones, 277 repositorios y 5,413 elementos; claves primarias de las cachés estables. |
| Cierre normal y liberación | APROBADO | Usuario confirmó Exit en ambas aperturas; proceso/listener ausentes, `shutdown-complete`, lock liberado. WAL/SHM ausentes al cierre final. |
| Credenciales GitHub/Jira | NO VERIFICADO | No se leyeron blobs de Credential Manager ni se hicieron Test Access o sincronizaciones. El esquema del identificador de Credential Manager y las identidades locales persistieron; eso no demuestra autenticación. |
| Pruebas automatizadas y auditorías | NO REPETIDAS | Alcance limitado a operación Personal y persistencia; las suites y auditorías previas conservan sus informes históricos. |

**Dictamen REL-02A.14C: ACTUALIZACIÓN COMPLETADA.** La instalación Personal 0.1.4 inició, migró de forma protegida, conservó la caché, se recuperó después del reinicio y cerró liberando los recursos. La certificación real de Jira y GitHub no cambia con esta actualización. Ver `docs/verification/REL-02A.14C-personal-upgrade.md`.

## REL-02A.14D — certificación corporativa GitHub (2026-11-27)

| Escenario | Resultado | Evidencia |
|---|---|---|
| GH-LIVE-01 Test Access | APROBADO | Flujo real HTTP 200, Connected, instalación/organización correctas y 276 repositorios informados; sin inspeccionar secretos. Los permisos efectivos por endpoint no se verificaron independientemente. |
| GH-LIVE-02 Discovery/paginación | PARCIAL | 278 repositorios disponibles en 3 páginas, sin descarga de actividad ni duplicados. Contradicción: run agregado `HttpRequestCount=0`, diagnóstico de operación `Requests=3`. |
| GH-LIVE-03 Selección monitorizada | APROBADO con límite visual | Cinco repositorios privados autorizados monitorizados por API; UI mostró `Sync monitored (5)`. El resaltado individual no fue claro para el usuario. |
| GH-LIVE-04 Sincronización selectiva | APROBADO | Dos runs controlados 5/5; cada uno 80 items, 86 requests, 32 diagnósticos, 0 fallidos; ramas, commits, PR, reviews, checks y workflows con datos. Commit Status respondió 200 sin datos, por lo que sus entradas reales no están certificadas. |
| GH-LIVE-05 Recuperación stale | APROBADO; causa histórica desconocida | Reintento autorizado solo de los ocho stale: 8/8 recuperados, 35 requests, 33 registros, 12.756 s; stale 0. Ocho HTTP 409 de repositorios vacíos quedaron como `NotApplicable`, no fallidos. |
| GH-LIVE-06 Idempotencia | APROBADO para dos runs controlados | 80 identidades/payloads estables, cero altas, bajas o duplicados; fecha global sin valor. Un tercer run monitoreado exitoso aparece en el historial, sin atribución confirmada. |
| GH-LIVE-07 Rendimiento | PARCIAL | Runs controlados 26.804 s y 23.307 s; concurrencia observada hasta 3 y sin retries. Memoria insuficiente para estimar pico. No comparable ni extrapolable a 275–276 repositorios. |
| GH-LIVE-08 UI | PARCIAL | Confirmación visual manual de GitHub con runs exitosos/stale 0 y Dashboard; no se observó exhaustivamente filtros, progreso, errores, diagnóstico y selección fila a fila. |
| GH-LIVE-09 Reinicio/persistencia | PARCIAL | Tras reinicio: health/UI/API 200, 278 disponibles, 5 monitorizados, stale 0, historial terminal conservado, sin job activo ni sync automática. SQLite read-only previa al reinicio: integrity ok, FK 0, 19 migraciones, sin duplicados. La integridad directa posterior al cierre final no se repitió por el aislamiento de LocalAppData de la herramienta. Usuario confirmó Exit; el sondeo local no encontró proceso/listener. |
| GH-LIVE-10 Aislamiento | APROBADO | La segunda instalación conservó repositorio, cuatro items, fingerprints, estado y fecha previos; sin cambios atribuibles a la actividad corporativa. |

**Dictamen REL-02A.14D: PARCIAL.** Autenticación, lectura, selección, sincronización selectiva, recuperación, idempotencia e aislamiento se demostraron. No se cierra la certificación corporativa: discrepancia contable de Discovery, ausencia de datos Commit Status, falta de verificación independiente de permisos efectivos y límites de medición/UI/validación final. No se hizo sync global ni escrituras remotas. Informe: `docs/verification/REL-02A.14D-github-corporate-final-certification.md`.

## REL-02A.14D.1 — cierre de verificaciones locales (2026-11-30)

| Escenario | Resultado | Evidencia |
|---|---|---|
| GH-DEF-01 Total de Discovery | REPRODUCIDO, corrección pendiente | 4/4 casos focales simulados. Tres páginas de 100/100/78, token nuevo o cacheado, 503 reintentado y 403 terminal. El backend no copia el contador al finalizar sin procesar repositorios. |
| GH-VAL-01 / GH-LIVE-09 SQLite Personal | APROBADO | Solo lectura. Integridad ok, FK 0, 19 migraciones, 279 repositorios, 5,413 items, cinco identidades monitorizadas coincidentes, stale 0, duplicados 0 y jobs activos 0. |
| GH-VAL-02 Recursos | APROBADO | PowerShell normal sin proceso DCC ni listener 5191. Lock canónico existente abierto en exclusividad y liberado por el helper. |
| GH-VAL-03 Permisos efectivos | CERRADO EN REL-02A.14D.5A | Lecturas funcionales acreditadas en 14D. El usuario confirmó los seis permisos efectivos Read-only en la captura de la instalación. |
| GH-VAL-04 Commit Status | LIMITACIÓN RESIDUAL | 26 GET HTTP 200 por run controlado previo. Cero entradas en los repositorios autorizados y 28 filas históricas fuera del alcance. Procesamiento sintético cubierto. |

**Dictamen acumulado: PARCIAL.** Se recomienda evaluar un candidato 0.1.5 tras revisión de la corrección backend y pruebas focales. Ver [informe REL-02A.14D.1](../verification/REL-02A.14D.1-github-final-findings.md).

## REL-02A.14D.2 — métricas de Discovery

| Escenario | Resultado |
|---|---|
| GH-DEF-01 | Corregido en backend. 7/7 pruebas Discovery en SQLite temporal, incluidas 3 páginas de 278 repositorios, reintento, errores y reapertura. |
| Comparación de otros modos, diagnóstico y durabilidad | 41/42 en la tanda relacionada. Los totales de Full, Selected, Monitored y Stale y los seis casos de recuperación abrupta aprobaron. |
| Cancelación Full durante el commit SQLite | Intermitencia abierta. La tanda final devolvió HTTP 409 y la repetición esperó una señal que no llegó. La base y el parche pasaron 1/1 cada uno con el mismo filtro aislado. |
| Build, launcher y modelo EF | Build Release limpio, cierre del launcher 1/1 y modelo EF sin cambios pendientes. |
| Permisos efectivos y Commit Status | Pendientes corporativos. Instrucciones de evidencia redactada y plan diferencial incluidos en el informe. |

**Dictamen: PARCIAL.** El cambio está implementado. Queda por revisar el fallo focal antes de generar 0.1.5. Ver [informe REL-02A.14D.2](../verification/REL-02A.14D.2-discovery-metrics-fix.md).

### Cierre de diagnóstico de cancelación Full

| Validación | Resultado |
|---|---|
| Objetivo aislado antes y después de GH-DEF-01 | Base 2/5, parche 3/5. Se reprodujo el estado durable incoherente en ambas revisiones. |
| Conjunto relacionado de 42 pruebas | Primer par 42/42 en ambas revisiones. Segundo grupo del parche interrumpido sin TRX tras confirmar la causa. Rondas restantes sin ejecutar. |
| Traza adicional de línea base | SQLite Error 5 durante el guardado del run como Cancelled tras el rollback. Job Failed/Persistence y respuesta HTTP 409. El mismo job tenía una solicitud iniciada en la barrera anterior al commit de caché. |
| SQLite y admisión | Apertura exclusiva, integridad y FK correctas en los cinco fixtures fallidos. Caché previa conservada. Cuatro pares Failed/Running y un CancelRequested/Cancelled. El run aún Running puede impedir otra sync hasta reconciliar. |
| Clasificación y liberación | **B, defecto preexistente del producto.** GH-DEF-01 se conserva. REL-02A.14D.2 permanece **PARCIAL**. Revisar corrección de cancelación antes de 0.1.5. La regresión completa queda pendiente. |

## REL-02A.14D.2A — cierre de consistencia durable de cancelación

| Validación | Resultado final |
|---|---|
| CANCEL-FIX-01 a CANCEL-FIX-10 | Aprobados. Job/Run coherentes, rollback y caché conservados, contención transitoria y persistente, HTTP 204/409/503, reinicio, admisión y modos de sincronización. |
| Focal y estabilidad | 17/17 focales, 10/10 repeticiones del caso original, 54/54 en cada una de tres tandas. |
| Regresión completa | 208/208: Unit 41, Launcher 4, Integration 163. Se excluyó el benchmark durable. |
| SQLite independiente y EF Core | 40/40 fixtures finales íntegros, 19 migraciones, cero FK inválidas, duplicados, pares incoherentes o trabajos activos. Modelo sin cambios pendientes. |
| Candidato | **REL-02A.14D.2A y REL-02A.14D.2 COMPLETOS. APTO PARA GENERAR CANDIDATO PORTABLE 0.1.5.** Certificación corporativa real aún parcial. |

Evidencia y campañas anteriores conservadas en el [informe 14D.2A](../verification/REL-02A.14D.2A-cancellation-durability-fix.md).

## REL-02A.14D.3 — Candidato portable 0.1.5

| Validación | Resultado |
| --- | --- |
| Snapshot, build y ZIP | Aprobados. Fuente `cbabbcc260780245f039af1eb2938d73683d0717`. Launcher y API 0.1.5.0. ZIP win-x64 autocontenido con 436 entradas. |
| Auditorías | npm y NuGet transitivo sin vulnerabilidades reportadas. React Doctor 82/100 con nueve advertencias. |
| PORT-015-01 a 05 | Aprobados con paquetes reales y SQLite temporal. Instalación limpia, compatibilidad 19→19, reinicio, reversión con copia independiente, seguridad y liberación de recursos. |
| PORT-015-06 | Cierre manual por **Exit** confirmado y liberación de recursos verificada. Revisión visual parcial por observaciones en GitHub y Despliegues. |
| PORT-015-07 | Aprobado. Trazabilidad verificada hasta el commit funcional y sus 208 pruebas aprobadas. |

El [informe 14D.3](../verification/REL-02A.14D.3-portable-0.1.5.md) conserva el hash, los resultados y las limitaciones de la certificación.

**Dictamen: PARCIAL.** Pendiente resolver la observación visual antes de calificar el candidato para actualización Personal.

## REL-02A.14D.4 — Actualización Personal 0.1.6

| Escenario | Estado |
| --- | --- |
| Candidato 0.1.6 | Build, lint, auditorías de dependencias y revisión visual focal aprobados. |
| Preflight, respaldo y primer inicio Personal | Aprobados. Respaldo validado, 19 migraciones, HTTP local 200 y caché disponible. |
| Revisión visual, primer Exit y reinicio Personal | Aprobados. Sincronización inactiva y caché e historial recuperados. |
| Cierre final Personal | Aprobado. Exit confirmado, proceso, puerto y lock liberados. Auditoría final con integridad correcta, 19 migraciones, cero errores FK, duplicados o trabajos huérfanos. |
| Discovery real | No ejecutado. Requiere autorización independiente. |
| Certificación GitHub corporativa | Parcial. Permisos efectivos, Commit Status en alcance y rendimiento global equivalente pendientes. |

Ver [informe de actualización Personal](../verification/REL-02A.14D.4-personal-0.1.6-upgrade.md).

## REL-02A.14D.5 — Discovery corporativo real

| Escenario | Estado |
| --- | --- |
| GH-LIVE-02 y GH-DEF-01 | Aprobados. Job y Run `Succeeded`. Resumen y detalle coinciden en 4 HTTP: 1 autenticación y 3 páginas, con 280 repositorios. |
| Commit Status | Limitación aceptada. HTTP 200 con cero registros reales en alcance, cobertura simulada aprobada. |
| GH-VAL-03 Permisos efectivos | Cerrado en 14D.5A. Configuración y concesión Read-only confirmadas por el usuario. All repositories delimita el acceso autorizado. Los cinco monitorizados delimitan la operación interna de DCC. |
| Rendimiento de Discovery | 14,453 s, 4 solicitudes, 0 reintentos. Comparación equivalente de alcance global pendiente. |
| Persistencia y cierre final | Aprobados. Job y Run `Succeeded`, contador 4 y caché conservados. Ambos Exit liberaron puerto y lock. SQLite íntegra, 19 migraciones, FK 0, cero duplicados o trabajos activos o huérfanos. |

**REL-02A.14D.5 y REL-02A.14D.5A: COMPLETOS. REL-02A: COMPLETO CON LIMITACIONES DOCUMENTADAS.** Certificación GitHub corporativa para uso Personal y aptitud para integración a develop. Ver [consolidación GH-LIVE-01 a GH-LIVE-10](../verification/REL-02A.14D.5-github-final-closure.md).
