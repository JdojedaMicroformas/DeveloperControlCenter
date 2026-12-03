# REL-02A — Certificación técnica de GitHub

**Resultado:** **PARCIAL**. Las pruebas automatizadas simuladas pasaron y el defecto de sincronización parcial fue corregido. No se utilizaron credenciales reales; la certificación contra un repositorio privado y sus recursos reales queda pendiente por alcance de esta fase.

## Preparación y seguridad del entorno

- Rama: feature/REL-02-integrations-certification; base de certificación documental `740f99f`.
- `main` y `develop` no se modificaron. No se inició conexión real ni operación remota.
- Las pruebas de integración crean SQLite temporal exclusiva; no se inició el host con perfil Personal ni se accedió a la base Personal.
- La matriz `docs/release/REL-02-test-matrix.md` fue revisada y registrada en el commit `740f99f`.
- Respaldos confirmados por lectura Git, sin modificación: `backup/develop-pre-rel-01` = `8b2a2581d1596c6fd6daeb00c180e39887392f2f`; `backup/develop-pre-stab-02c` = `9226fde54de070cd9bbd0463461f58215442d3a0`.

## Inventario técnico del conector

### Autenticación y credenciales

`GitHubRemoteClient.cs` genera JWT RS256 con App ID, `iat` un minuto atrasado y expiración de nueve minutos. Solicita tokens de instalación con `POST /app/installations/{installation_id}/access_tokens`; el token se guarda en memoria por App ID/Installation ID y se renueva cuando faltan cinco minutos o menos para expirar. La fábrica se registra como singleton en `ApiHost`, por lo que su caché vive en memoria durante la instancia.

`WindowsGitHubPrivateKeyStore.cs` usa Win32 Credential Manager (`CredWriteW`, `CredReadW`, `CredDeleteW`) en la clave por instalación `DeveloperControlCenter:GitHubApp:{id}`. `GitHubInstallation` no contiene campo de PEM/token; el request local recibe PEM al configurar y las respuestas `GitHubInstallationView` no lo incluyen. `GitHubApiTests.InstallationSyncPersistsOfflineCacheAndNeverReturnsPrivateKey` verifica que la clave PEM no vuelve en la respuesta. La interacción con el almacén real no se ejecutó aquí y requiere verificación Windows con una instalación autorizada; la conclusión actual sobre la API del almacén procede de inspección del código.

### Endpoints remotos, permisos y pruebas

| Operación remota | Endpoint consumido | Permiso de repositorio documentado | Código y evidencia |
|---|---|---|---|
| Emitir token de instalación | POST `/app/installations/{id}/access_tokens` | Autenticación de GitHub App; no es una escritura de negocio | `GitHubRemoteClient.GetInstallationTokenAsync`; prueba JWT/renovación y conteo del POST. |
| Repositorios concedidos | GET `/installation/repositories` | Metadata: read es la configuración base de la App; la referencia del endpoint de installation token no exige permiso granular adicional | `GetInstallationRepositoriesAsync`; paginación y repositorio privado sintético cubiertos por `ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData`, además de respuesta vacía. |
| Ramas y commits | GET `/repos/{owner}/{repo}/branches`, `/commits` | Contents: read | `GetRepositoryItemsAsync`; lista de ramas vacía y commit sintético cubiertos por el handler. |
| Pull requests y revisiones | GET `/repos/{owner}/{repo}/pulls`, `/pulls/{number}/reviews` | Pull requests: read | Prueba de PR open/closed/merged y reviews vacías o múltiples. Las revisiones se solicitan por PR. |
| Estados de commit | GET `/repos/{owner}/{repo}/commits/{sha}/statuses` | Commit statuses: read | El fixture cubre pending/success/failure. |
| Check Runs | GET `/repos/{owner}/{repo}/commits/{sha}/check-runs` | Checks: read | El fixture cubre queued/pending, success y failure. |
| Workflow Runs | GET `/repos/{owner}/{repo}/actions/runs` | Actions: read | El fixture cubre in_progress, success y failure. |

La tabla se cotejó con [permisos requeridos por endpoints para GitHub Apps](https://docs.github.com/en/rest/authentication/permissions-required-for-github-apps), la [lista de repositorios accesibles a la instalación](https://docs.github.com/en/rest/apps/installations#list-repositories-accessible-to-the-app-installation), y las referencias oficiales de [commits](https://docs.github.com/en/rest/commits/commits), [pull requests](https://docs.github.com/en/rest/pulls/pulls), [reviews](https://docs.github.com/en/rest/pulls/reviews), [statuses](https://docs.github.com/en/rest/commits/statuses), [checks](https://docs.github.com/en/rest/checks/runs) y [workflow runs](https://docs.github.com/en/rest/actions/workflow-runs). No se solicita permiso de escritura.

Los métodos POST/PUT/DELETE de `GitHubEndpoints` guardan configuración o asociaciones locales. En el cliente remoto, la única solicitud POST es la emisión del token; consultas de datos usan GET. Redirecciones están desactivadas y URLs verificadas contra HTTPS y host exacto `api.github.com`, incluso para `Link: rel="next"`.

### Paginación, límites y errores

- `GetAllAsync` usa `per_page=100`, sigue `Link` y limita cada operación a 20 páginas; si hay una página adicional, devuelve error explícito en lugar de truncar silenciosamente.
- La sincronización procesa como máximo 100 PRs y descarga hasta 100 commits para cache, pero consulta statuses/check runs solo para los primeros 30 commits. Son límites observables; no equivalen a cobertura histórica ilimitada.
- 401 se clasifica InvalidCredentials; 403 como InsufficientPermissions, salvo rate limit; 404 devuelve un mensaje genérico que no distingue ausencia de falta de autorización; 429 y 403 de límite se clasifican RateLimited.
- 408/502/503/504, timeout y fallo de transporte se clasifican Offline. 500 se clasifica Error. El cuerpo upstream no se incluye en mensajes públicos. Las excepciones se traducen a texto seguro y el cliente no registra cuerpos ni Authorization.
- Se reintentan 429 y 403 identificados como límite, con un máximo total de tres intentos. `Retry-After` y `X-RateLimit-Reset` se acotan a 1–60 segundos; el límite secundario usa espera acotada/cancelable. 5xx y timeout no tienen retry automático.

### Caché y sincronización

`GitHubApplicationService` identifica repositorios por ID GitHub, hace upsert de repositorios y elementos por `(GitHubRepositoryId, Kind, ExternalKey)` y mantiene asociaciones locales. Los fallos no eliminan filas: los elementos afectados se marcan stale, el último error se guarda redactado y la consulta local sigue disponible. `GitHubApiTests.InstallationSyncPersistsOfflineCacheAndNeverReturnsPrivateKey` verifica sincronización, rename/ID, persistencia de asociación Jira confirmada/descartada tras sincronizar de nuevo, error offline y recuperación de datos cacheados.

No hay vencimiento automático de caché por edad. `IsStale` pasa a true al fallar una sincronización; un repositorio cacheado que nunca volvió a sincronizarse no se marca stale solo por transcurrir el tiempo. La matriz de REL-02 pedía validar caché caducada: ese criterio queda **NO VERIFICADO** hasta que se defina un TTL o semántica de antigüedad. Una lectura remota exitosa tampoco elimina elementos antiguos que ya no aparecen en una respuesta; esto preserva historial, pero la UI no distingue claramente dato histórico ausente del actual.

## Resultados automatizados

Los siguientes casos se ejecutaron con handlers HTTP simulados y SQLite temporal; no representan certificación real de GitHub:

| Escenario | Estado | Prueba/evidencia |
|---|---|---|
| JWT RS256, claims y expiración; token cacheado y renovación antes del vencimiento | APROBADO | `AppJwtIsRs256SignedAndExpiresWithinTenMinutes`, `ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData`. |
| PEM inválido antes de cualquier petición | APROBADO | `InvalidPrivateKeyIsRejectedBeforeMakingAnyRequest`. |
| Repositorio privado sintético, rename por ID estable, paginación y lista vacía | APROBADO | `ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData`, `EmptyInstallationRepositoryListIsAValidResponse`. |
| PR open/closed/merged; PR sin reviews y con múltiples reviews | APROBADO | `ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData`, `PullRequestsCanHaveNoReviewsOrMultipleReviews`. |
| Commit statuses y checks/workflows pending, success, failure | APROBADO | `ClientPaginatesCachesTokensRenewsBeforeExpiryAndOnlyReadsRepositoryData`. |
| 401, 403, 404, 429, 500 y 503 | APROBADO | `UnauthorizedInstallationMapsToInvalidCredentialsWithoutLoggingResponseBody`, `InstallationWithoutRepositoryAccessMapsToInsufficientPermissions`, `RepositoryHttpErrorsAreClassifiedAndResponseBodiesAreRedacted`, `RateLimitIsRetriedWithABoundedRetryAfter`, `PersistentRateLimitStopsAfterThreeAttempts`. |
| Timeout y fallo de red | APROBADO | `RequestTimeoutIsClassifiedAsOfflineWithoutLeakingTransportDetails`, `NetworkFailureIsClassifiedAsOfflineWithoutLeakingTransportDetails`. |
| Caché SQLite/offline, asociaciones manuales y textos con token sintético | APROBADO | `InstallationSyncPersistsOfflineCacheAndNeverReturnsPrivateKey`. La prueba de texto comprueba redacción de un patrón falso; no usa secreto real. |
| Fallo parcial de un repo no avanza `LastSuccessfulSyncAtUtc` y conserva cache stale | APROBADO tras corrección | `PartialRepositoryFailurePreservesPreviousSuccessfulSyncTimestampAndCache`. |
| Credencial ausente al sincronizar marca InvalidCredentials y conserva cache stale | APROBADO tras corrección | `MissingCredentialOnSyncMarksInstallationInvalidAndRetainsStaleCache`; la clave fue eliminada del almacén falso en memoria, no del Credential Manager real. |
| Caché vencida únicamente por edad | NO VERIFICADO | No hay TTL configurado/implementado actualmente. |
| Recuperación de token desde Credential Manager real y repo privado real | REQUIERE CREDENCIALES REALES | Prohibido por el alcance actual; revisión del adaptador no sustituye la prueba real. |
| PR/reviews/CI reales privados y permisos instalados | REQUIERE CREDENCIALES REALES | No hubo solicitudes reales durante esta certificación. |

## Defecto y corrección

`GitHubApplicationService.SynchronizeAsync` asignaba `LastSuccessfulSyncAtUtc` incluso si uno o varios repositorios fallaban mientras la instalación respondía. Esto hacía que un resultado parcial pareciera sincronización totalmente exitosa. La corrección solo avanza la fecha y marca Connected cuando todos los repositorios terminan; un resultado parcial conserva la fecha exitosa anterior, su error y los datos cacheados como stale. Se añadió la regresión de persistencia indicada arriba.

Además, la lectura de clave desde `ClientAsync` ocurría fuera del `try/catch` de la sincronización. Si faltaba una credencial en Credential Manager, HTTP devolvía 401 pero la instalación no persistía `InvalidCredentials` ni marcaba la caché stale. La lectura ahora está dentro del manejo existente de `GitHubRemoteException`; la prueba borra solo la clave del `FakeKeyStore` y demuestra estado redactado y caché recuperable. No se modificaron esquemas ni se agregó funcionalidad ajena a la certificación.

También se corrigió una frase obsoleta en `docs/architecture/github-integration.md` que decía que no había GitHub App instalada. La evidencia versionada de INC-04.1 ya certifica parcialmente una App pública real. La documentación ahora refleja ese estado y aclara el permiso base de metadata para el endpoint de instalación.

## Validaciones ejecutadas

- `dotnet build DeveloperControlCenter.sln -c Release`: aprobado, 0 advertencias y 0 errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build`: aprobado, 153/153 (41 unitarias, 109 integración, 3 launcher), 0 fallos/omitidas.
- Suite filtrada `FullyQualifiedName~GitHub`: 21/21 aprobadas.
- `dotnet ef migrations has-pending-model-changes ... --no-build`: sin cambios pendientes. EF Tools 10.0.9 avisa que el runtime es 10.0.13.
- No se modificaron modelos ni migraciones; no se ejecutó npm porque el frontend no cambió.
- `git diff --check`: resultado se registrará junto al commit de este informe después de revisar el diff.

## Límites y dictamen

REL-02A queda **PARCIAL**: la cobertura automatizada de protocolo, errores, caché, redacción y sincronización pasó; no se usaron credenciales reales conforme a la restricción. Quedan pendientes el repositorio privado, PR/reviews/CI reales, validación efectiva del almacén Windows con una conexión autorizada y definir/validar vencimiento temporal de caché. No se inició REL-02B ni se tocó Jira, `main`, `develop`, una base Personal ni recursos remotos.

## REL-02A.1 — Preparación y prueba real controlada

### Preparación verificada

- Rama `feature/REL-02-integrations-certification`, HEAD `bb9588c2d81b8086d4adf63a2e5fad9e246feee8`; árbol limpio antes de esta actualización. `main` y `develop` no se modificaron.
- Permisos mínimos documentados por endpoint: Metadata read (base para listar repositorios de instalación), Contents read (ramas/commits), Pull requests read (PR/reviews), Commit statuses read, Checks read y Actions read. No hay permisos `write` solicitados. El único `POST` remoto emite el token de instalación; las consultas de datos son `GET` a `api.github.com` por HTTPS.
- El formulario local **GitHub → Agregar instalación** recibe App ID, Installation ID y PEM. La respuesta no devuelve el PEM; la clave se guarda bajo `DeveloperControlCenter:GitHubApp:{installation-guid}` en Windows Credential Manager. App ID e Installation ID son metadatos SQLite; los tokens de instalación viven en memoria.
- Se consultó únicamente la lista de nombres de destinos de Credential Manager, sin leer blobs: `GitHubAppCredentialTargets=0` para el usuario Windows de esta sesión. Por tanto, no hay una entrada disponible en este perfil para verificar recuperación o autenticación ahora.
- La evidencia de INC-04.1 identifica como único repositorio real observado uno público, sin PR ni resultados CI. No consta un repositorio privado de prueba seleccionado/autorizado para esta sesión.
- No se abrió la base Personal, no se inició DCC contra una base real y no se realizó ninguna petición a GitHub en REL-02A.1. Con credencial no disponible y repositorio privado no identificado, se detuvieron las pruebas reales antes de conectarse.

### Estado por escenario REL-02A.1

| Escenario | Estado | Evidencia/limitación |
|---|---|---|
| Rama, árbol y documentación de permisos | APROBADO | HEAD indicado arriba; árbol limpio antes de editar este informe; permisos cotejados con arquitectura y matriz versionadas. |
| Existencia de credencial de GitHub App en el perfil Windows actual | BLOQUEADO POR CREDENCIALES O PERMISOS | Enumeración de nombres de destino: cero entradas `DeveloperControlCenter:GitHubApp:`. No se accedió al contenido de credenciales. |
| Repositorio privado autorizado seleccionado | BLOQUEADO POR CREDENCIALES O PERMISOS | La certificación real previa cubre solo un repositorio público; no se proporcionó/identificó uno privado autorizado para esta ejecución. |
| Autenticación real, lectura privada y sincronización/cache real | BLOQUEADO POR CREDENCIALES O PERMISOS | No se hicieron llamadas remotas ni se usó SQLite Personal. |
| PR, revisiones y CI reales | NO VERIFICADO | La evidencia anterior no encontró PR ni filas CI; la simulación automatizada no sustituye datos reales. |
| Solo lectura y ausencia de escrituras de negocio | APROBADO POR REVISIÓN TÉCNICA; NO OBSERVADO EN TRÁFICO REAL EN ESTA SESIÓN | Código limita consultas de datos a GET; POST protocolario solo solicita token. Sin tráfico real de REL-02A.1. |
| Errores 401/403/404/429/500, timeout y recuperación | APROBADO AUTOMATIZADO; NO VERIFICADO EN VIVO | Cobertura HTTP simulada y SQLite temporal descrita en la sección de pruebas automatizadas; no se provocaron condiciones en una cuenta real. |
| Renovación/expiración de token | APROBADO AUTOMATIZADO; NO VERIFICADO EN VIVO | El token expira/renueva según pruebas con reloj/HTTP simulado; no se esperó ni invalidó un token real. |
| Caché offline | APROBADO AUTOMATIZADO; CERTIFICACIÓN REAL PREVIA PARCIAL | INC-04.1 documenta una prueba offline real y recuperación para el repositorio público; no se repitió aquí. |
| Caducidad por edad de caché | NO VERIFICADO | El conector no implementa TTL por edad. |

### Pasos concretos para habilitar la certificación restante

1. En Windows, confirmar que la GitHub App está instalada y que su propietario autorizó específicamente un repositorio privado de prueba. El usuario debe identificarlo en la sesión; no usar repositorios ajenos ni ampliar permisos durante la prueba.
2. Iniciar DCC con `Database:PersonalPath` apuntando a una SQLite temporal exclusiva y verificar la ruta efectiva antes de iniciar el host. No reutilizar ni copiar `personal.db`.
3. En **GitHub → Agregar instalación**, ingresar App ID, Installation ID y PEM directamente en la UI local. No pasar el PEM por chat, argumentos de proceso, archivos, shell history ni evidencia. Esto crea metadatos para la base aislada y almacena la clave en el Credential Manager del usuario actual bajo el nuevo ID local de instalación.
4. Usar **Test access** y confirmar que aparece el repositorio privado autorizado; ejecutar **Sync** y registrar únicamente conteos, categorías de estado, fecha UTC redactada y resultado de persistencia. Comparar branches/SHAs y recursos solo cuando el propietario haya autorizado su consulta. No adjuntar nombres privados, payloads ni tokens.
5. Reiniciar DCC manteniendo esa misma SQLite temporal y perfil Windows; comprobar recuperación de conexión, caché y lectura offline. Revisar logs únicamente por presencia/ausencia de secretos, sin copiar valores.
6. Al terminar, borrar la conexión temporal desde DCC (el endpoint local de eliminación también elimina la clave asociada a Credential Manager), cerrar el host y conservar o retirar la base temporal según la política local. Si se instaló la App exclusivamente para esta certificación, el propietario puede desinstalarla/revocar el acceso desde GitHub después de completar la prueba; no cambiar permisos ni desinstalar una instalación productiva como parte de esta ejecución.

### Dictamen REL-02A.1

**PARCIAL — bloqueado para certificación real completa.** La auditoría de configuración y permisos se completó sin exponer secretos. No se ejecutó autenticación ni lectura real en esta sesión porque el perfil Windows no tiene destino de credencial GitHub App y no hay repositorio privado de prueba identificado como autorizado. Los resultados automatizados y la certificación real previa limitada a un repositorio público se mantienen diferenciados; no se presentan como evidencia de acceso privado. REL-02B no se inició.

## REL-02A.2 — Intento de certificación con configuración existente

### Inspección segura

- Rama `feature/REL-02-integrations-certification`; HEAD inicial `7fb3fde3482900a183c40d45efa1a1f762a7abe2`. El árbol estaba limpio al comenzar esta sesión.
- No se encontró un proceso `DeveloperControlCenter` ni listener en el puerto local `5191`. `GET /health` no estuvo disponible.
- La consulta de procesos mediante CIM fue denegada por el entorno; no se obtuvo ruta ejecutable ni configuración de proceso. Por ello no se pudo determinar si la conexión que el usuario configuró usa perfil Personal o una base temporal.
- No se abrió ni consultó ninguna base SQLite, no se accedió a Credential Manager en esta fase y no se llamó a GitHub.

### Estado REL-02A.2

**BLOQUEADO — instancia local no disponible y perfil sin determinar.** No hay evidencia nueva de autenticación, repositorios, PR, revisiones, CI, sincronización o caché real. Esto no indica un fallo del conector ni invalida la certificación pública parcial histórica. Para continuar, iniciar DCC y confirmar si está usando `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` o una SQLite temporal. Si usa Personal, hace falta autorización explícita para operar desde la UI local en el alcance de solo lectura/sincronización descrito abajo; no se inspeccionará directamente el archivo.

### Límites de autorización para continuar

Con la instancia activa y el perfil identificado, el usuario debe autorizar expresamente las operaciones desde DCC: consultar el estado de la conexión, ejecutar **Test access**, ejecutar una sincronización de lectura, abrir caché de repositorios/PR/reviews/checks/workflows y comprobar recuperación offline. La sincronización puede actualizar la caché local. No se crearán ni modificarán recursos remotos, permisos, configuración de App, PR, issues ni workflows. Debe confirmarse además que la instalación de GitHub App autoriza al menos un repositorio privado de prueba; no es necesario incluir su nombre en el informe.

### Reintento después de autorización del usuario

El usuario confirmó autorización para consultar estado, ejecutar **Test access**, sincronizar en modo de lectura y revisar caché/recuperación offline sobre la base Personal, sin abrir el archivo SQLite directamente ni modificar GitHub. Al reintentar, la terminal de esta sesión no encontró listener en `127.0.0.1:5191` y la enumeración de ventanas de Computer Use no mostró DCC ni una pestaña local correspondiente. No se inició otra instancia para evitar riesgo de selección de perfil o competencia por el lock. No se realizó ninguna petición local o remota y no cambió la caché.

**Estado tras autorización: BLOQUEADO POR INSTANCIA NO ACCESIBLE DESDE ESTA SESIÓN.** La autorización sí está concedida; falta que el DCC que contiene la conexión quede visible/accesible en el contexto de herramientas de esta sesión para ejecutar y observar las operaciones delimitadas. No se interpreta este bloqueo como error de autenticación o del conector.

El usuario posteriormente aportó evidencia manual desde PowerShell normal de Windows de que el launcher portable 0.1.1 sí está activo: PID `38212` posee el listener `127.0.0.1:5191`; `/health` respondió HTTP 200 con `{"status":"Healthy"}`. Esta evidencia confirma disponibilidad del runtime, pero no incluye resultados de GitHub ni hace visible esa instancia a las herramientas aisladas de esta sesión. No se intentó iniciar un segundo host.

## Actualización REL-02A.14D — certificación corporativa (2026-11-27)

El usuario autorizó operaciones remotas GitHub exclusivamente de lectura desde DCC Personal 0.1.4. Test Access real concluyó HTTP 200/Connected; Discovery enumeró 278 repositorios en tres páginas; cinco repositorios privados quedaron monitorizados y dos runs controlados procesaron 80 items cada uno. Se recuperaron los ocho repositorios previamente stale con reintento selectivo autorizado. La segunda sincronización controlada fue idempotente (sin altas, bajas, cambios de identidad o duplicados en el conjunto medido). La caché e historial reaparecieron tras reiniciar; otra instalación conservó sus fingerprints. El usuario confirmó visualmente ejecuciones Monitored exitosas, stale=0, Dashboard y Exit.

El dictamen consolidado continúa **PARCIAL**, no bloqueado: el resumen agregado de Discovery dice 0 requests mientras el detalle demuestra 3; Commit Status no tuvo entradas; permisos efectivos no se cotejaron de forma independiente; la revisión UI fue acotada y la inspección final SQLite/lock después del último reinicio no pudo repetirse desde la herramienta, cuyo LocalAppData se redirige a un AppContainer. No se atribuye causa a los stale históricos ni se extrapolan métricas de cinco repositorios a toda la organización. No se realizaron escrituras remotas, sincronización global ni Jira. Detalle: `docs/verification/REL-02A.14D-github-corporate-final-certification.md`.

## Actualización REL-02A.14D.5 — 2 de diciembre de 2026

GH-DEF-01 quedó verificado en el Discovery corporativo real con Personal 0.1.6. Job y Run finalizaron `Succeeded`, con cuatro solicitudes coherentes con el detalle y 280 repositorios descubiertos. El usuario aceptó el límite de Commit Status. La auditoría final confirmó la persistencia y la liberación de recursos.

REL-02A.14D.5A cerró **GH-VAL-03** con la confirmación del usuario sobre la configuración y la captura de los seis permisos efectivos de solo lectura. **All repositories** abarca los repositorios corporativos actuales y futuros. Los cinco monitorizados delimitan la selección operativa de DCC. La comparación equivalente de rendimiento global sigue sin realizar.

**REL-02A: COMPLETO CON LIMITACIONES DOCUMENTADAS. Integración GitHub corporativa certificada para uso Personal y apta para integración a develop tras autorización.** Ver [informe de cierre](REL-02A.14D.5-github-final-closure.md).
