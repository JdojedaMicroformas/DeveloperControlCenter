# REL-02A.5 — Certificación funcional real de GitHub App

**Dictamen: PARCIAL**

**Fecha de ejecución:** 2026-11-24 (UTC)

**Rama:** `feature/REL-02-integrations-certification`

**HEAD base:** `a9119a2cb19e34707421300a778d6836216376f6`

## Alcance y preparación

- Se confirmó la rama y el árbol limpio antes de las pruebas.
- Se confirmó el respaldo REL-02A.4 en `%LOCALAPPDATA%\DeveloperControlCenter\backups\personal-before-0.1.2-8495c9ae593049efb6832e292993cf5d.db`, SHA-256 `70835B2F1C0ED3D08B80F5FB5469C87D9B8F1713B29CAC66ED494F9EEEA45277`; `integrity_check=ok`, cero violaciones FK y 14 migraciones.
- No había otra instancia DCC ni listener en 5191. El launcher ejecutado fue el extraído 0.1.2 y se configuró el perfil `Personal` con la ruta efectiva `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`.
- `/health` respondió HTTP 200 y el listener pertenecía al launcher en `127.0.0.1:5191`.
- La API local devolvió una instalación configurada. El valor secreto de Credential Manager no se exportó ni mostró. La autenticación real posterior confirma que DCC pudo recuperar y usar esa clave.
- No se cambió configuración ni permisos de GitHub App. No se creó ni modificó ningún recurso remoto.

## Matriz de resultados

| Capacidad | Esperado | Resultado observado | Evidencia | Estado |
|---|---|---|---|---|
| JWT de GitHub App y token de instalación | GitHub acepta la autenticación de la instalación | `Test access` finalizó en `Connected`; una instalación y un repositorio autorizados | Real: `POST` local `/api/github/installations/{id}/test` respondió correctamente en 1.05 s. La ruta de código genera JWT RS256, intercambia el token de instalación y consulta la lista de repositorios. El token vive en memoria. | APROBADO |
| Acceso a repositorios privados | Leer al menos un repositorio privado seleccionado | No había repositorios privados en la instalación consultada | Real: 1 repositorio autorizado, 0 privados. No se inventó ni se solicitó acceso a otro repositorio. | NO VERIFICADO |
| Repositorio público y caché inicial | Repositorio visible con identidad estable | 1 repositorio público, sin datos privados revelados en el informe | Real: la lista de instalación y la sincronización identificaron el mismo ID estable; se reportan conteos solamente. | APROBADO |
| Ramas y commits | Recuperar y persistir ramas/SHA | 1 rama y 3 commits | Real: primera sincronización completada en 14.72 s, 1 repositorio y 4 elementos, `IsStale=false`. | APROBADO |
| Pull Requests | Recuperar PR existentes | La lista consultada no devolvió PR | Real: no había PR para comprobar estados. | NO VERIFICADO |
| Reviews | Recuperar reviews de PR | No había PR sobre los que consultar reviews | Real: el cliente solo solicita reviews por PR; no se fabricó contenido remoto. | NO VERIFICADO |
| Commit statuses, Check Runs y Workflow Runs | Recuperar resultados reales de CI | No se encontraron elementos de estas categorías; el total cacheado fue 1 rama + 3 commits | Real: la sincronización no quedó stale. No hubo datos que permitieran comprobar estados pending/success/failure. | NO VERIFICADO |
| Paginación | Continuar una consulta mediante `Link rel="next"` | No apareció página siguiente en el conjunto real | Real: respuestas dentro de una página. La continuación de páginas se cubrió con HTTP simulado, no en vivo. | NO VERIFICADO |
| Idempotencia | Repetir sync sin crear duplicados | 1 repositorio y 4 elementos antes y después; identidades estables | Real: segunda sincronización en 3.22 s, `IsStale=false`, cuatro elementos únicos; fecha exitosa avanzó a `2026-11-24T05:59:13.9275344Z`. | APROBADO |
| Recuperación tras reinicio | Cache disponible antes de otra sincronización | `Connected`, 1 repositorio, 4 elementos, cero duplicados y misma fecha exitosa | Real: se cerró la instancia anterior por bandeja, se reinició 0.1.2 con la misma ruta Personal y se hicieron solo GET locales. `/health`, `/`, `/api/projects/`, `/api/github/installations`, `/api/github/repositories` y el JS React devolvieron HTTP 200. No se hizo otro sync. | APROBADO |
| Frontend visible | Mostrar la instalación y su caché en pantalla | Recursos de React y API local disponibles; no se obtuvo confirmación visual | Real HTTP: portada y JS entregados. La revisión visual quedó sin confirmar; el usuario indicó que no encontraba la opción Salir de la bandeja. | NO VERIFICADO |
| Offline y recuperación de red | Mantener cache durante desconexión y reconciliar al volver | Cache local recuperada tras reinicio; no se interrumpió conectividad | Real: lectura desde caché sin invocar endpoints remotos. Recuperación tras una falla real no se probó. Automatizado: pruebas aisladas de cache offline. | PARCIAL |
| Respuestas 401/403/429, timeout y redacción | Estado correcto, cache preservada, sin filtrar respuestas | No se provocaron esos errores reales | Automatizado: 19/19 pruebas GitHub aprobaron, incluidos errores, rate limit acotado, paginación y redacción. Real: no se revocaron credenciales, no se cambiaron permisos ni se indujo rate limit. | APROBADO AUTOMATIZADO / NO VERIFICADO REAL |
| Regresión de sync parcial | No adelantar fecha exitosa ni destruir cache | Comportamiento correcto en escenario controlado | Automatizado: `PartialRepositoryFailurePreservesPreviousSuccessfulSyncTimestampAndCache`, 2/2 pruebas focalizadas pasaron; incluido además en el grupo GitHub 19/19. | APROBADO AUTOMATIZADO |
| Regresión de credencial ausente | Marcar `InvalidCredentials` y conservar cache | Comportamiento correcto con almacén falso en memoria | Automatizado: `MissingCredentialOnSyncMarksInstallationInvalidAndRetainsStaleCache`, sin borrar la clave real. | APROBADO AUTOMATIZADO |
| Integridad SQLite y secretos | Base íntegra; ningún token/PEM en modelo, log, respuestas o datos persistidos | `integrity_check=ok`, cero FK, 14 migraciones; 1 instalación, 1 repositorio, 4 elementos. Cero columnas tipo secreto y cero patrones JWT/PAT/PEM en texto escaneado. | Real: snapshot consistente con SQLite Online Backup API hacia memoria; no se escribió copia a disco. Cero patrones en log de inicio y respuestas locales escaneadas. La entrada de Credential Manager se comprobó sin leer el blob. | APROBADO |
| Escrituras remotas | Ninguna escritura de negocio | No se modificaron repositorios, PR, checks, workflows ni permisos | Revisión de código y operación real: GET para datos; POST remoto únicamente para emitir el token de instalación. El cliente no contiene métodos remotos PUT/PATCH/DELETE. | APROBADO |
| Permisos mínimos instalados | Confirmar los permisos efectivos en la configuración de la App | No se inspeccionó la pantalla de permisos | No se cambiaron permisos. La lectura real del repositorio público funcionó, pero no certifica el acceso privado ni cada permiso configurado. | NO VERIFICADO |

## Endpoints y límites de la evidencia real

El flujo real usó los endpoints locales de Test access y Sync. Según el cliente de DCC, el intercambio de token usa `POST https://api.github.com/app/installations/{installationId}/access_tokens`; las consultas de datos usan GET a:

- `/installation/repositories`
- `/repos/{owner}/{repo}/branches`
- `/repos/{owner}/{repo}/commits`
- `/repos/{owner}/{repo}/pulls`
- `/repos/{owner}/{repo}/pulls/{number}/reviews` cuando hay PR
- `/repos/{owner}/{repo}/commits/{sha}/statuses`
- `/repos/{owner}/{repo}/commits/{sha}/check-runs`
- `/repos/{owner}/{repo}/actions/runs`

La sincronización real no tuvo PR, reviews, statuses, check runs ni workflow runs para certificar contenido; no produjo enlaces a páginas siguientes. No se capturó tráfico TLS ni se inspeccionó la configuración de permisos en GitHub. Los 401/403/429 y la paginación se verificaron solo mediante pruebas automatizadas simuladas.

## Suite automatizada

Comando ejecutado, con bases SQLite temporales y remotos HTTP simulados:

```powershell
dotnet test tests/DeveloperControlCenter.IntegrationTests/DeveloperControlCenter.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~GitHubRemoteClientTests|FullyQualifiedName~GitHubApiTests"
```

Resultado: **19 aprobadas, 0 fallidas, 0 omitidas**. Incluye paginación, renovación de token, respuestas 401/403/404/429, 5xx, timeout, permisos insuficientes, ausencia de reviews y escenarios de caché. No es evidencia de llamadas reales para esos casos.

Las dos regresiones solicitadas también se ejecutaron de forma focalizada: **2/2 aprobadas**. Usaron TestHost/SQLite temporal y un almacén de claves falso; no tocaron Credential Manager ni la base Personal.

## Dictamen y pendientes

**PARCIAL.** La autenticación real, lectura del repositorio público, sincronización, segunda sincronización idempotente y recuperación de cache tras reinicio están aprobadas. No se declara certificación completa porque no existe un repo privado disponible y no había PR/reviews/CI ni paginación real. Tampoco se confirmó visualmente el frontend ni se inspeccionaron los permisos exactos instalados.

La instancia personal 0.1.2 quedó activa después de la verificación de persistencia (PID 19576, listener loopback). No se detuvo por la fuerza cuando el usuario no encontró la opción Salir. No hubo operaciones de escritura remota; la caché local sí se actualizó con la sincronización autorizada.

La certificación Jira REL-02B no se inició.
