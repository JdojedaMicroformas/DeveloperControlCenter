# Integración de GitHub App

## Alcance

INC-04 consulta repositorios de una instalación de GitHub App configurada por el usuario. No enumera repositorios de la cuenta fuera de la instalación, no realiza escrituras de código, no crea ni modifica pull requests, no ejecuta workflows y no ejecuta contenido recibido.

## Modelo y almacenamiento

- `RepositoryRemote` guarda todas las combinaciones de URL fetch/push por nombre de remoto. `Repository.RemoteUrl` continúa disponible para compatibilidad. La migración `GitHubIntegration` copia cada valor histórico no vacío a `origin`.
- `GitHubInstallation` guarda IDs y estado operacional, nunca secretos.
- `GitHubRepository` representa la contraparte remota por el ID numérico estable de GitHub; `FullName` y `OwnerLogin` son nombres actualizables.
- `RepositoryGitHubLink` conserva enlaces automáticos desde URL de remoto y enlaces confirmados manualmente. Las sincronizaciones nunca demueven ni reemplazan los enlaces confirmados.
- `GitHubItem` mantiene ramas, commits, PRs, reviews, statuses, check runs y workflow runs con una clave externa única por repositorio y tipo.
- `GitHubJiraAssociation` apunta al ID local concreto de `JiraIssue`; estados `Suggested`, `Confirmed` y `Dismissed` son independientes de la sincronización.

La caché se mantiene si una llamada falla. Los datos existentes se marcan como desactualizados ante fallos de instalación o repositorio. No se eliminan filas por falta de permiso, porque un `403` o `404` no prueba ausencia del recurso.

## API local

- `GET/POST /api/github/installations`, `DELETE /api/github/installations/{id}`.
- `POST /api/github/installations/{id}/test` valida la autenticación y lista los repositorios permitidos.
- `POST /api/github/installations/{id}/sync` actualiza la caché.
- `GET /api/github/repositories` filtra por texto, repositorio local, tipo de actividad e incluye datos antiguos por defecto.
- `PUT /api/github/repositories/{githubId}/local-links/{localRepositoryId}?remove=...` modifica una asociación local.
- `GET/PUT /api/github/repositories/{githubId}/jira-associations` consulta sugerencias y confirma o descarta una relación local.

El campo de clave PEM aparece solo en el cuerpo local de creación y nunca en respuestas. Para autenticar con GitHub se firma un JWT RS256 de nueve minutos (`iat` retrocede un minuto para tolerancia del reloj), se solicita un Installation access token y se mantiene en memoria. El token se renueva cuando le quedan cinco minutos o menos. La clave se lee y escribe en Windows Credential Manager bajo una clave por instalación.

## Permisos por endpoint

Se verificaron contra [GitHub App permissions required for REST API endpoints](https://docs.github.com/en/rest/authentication/permissions-required-for-github-apps):

| Consulta remota | Endpoint | Permiso de repositorio |
| --- | --- | --- |
| Repositorios permitidos de la instalación | `GET /installation/repositories` | Metadata: read (baseline; el endpoint de installation token no requiere permiso adicional) |
| Ramas y commits | `GET /repos/{owner}/{repo}/branches`, `GET /commits` | Contents: read |
| Pull requests y reviews | `GET /pulls`, `GET /pulls/{number}/reviews` | Pull requests: read |
| Commit statuses | `GET /commits/{ref}/statuses` | Commit statuses: read |
| Check runs | `GET /commits/{ref}/check-runs` | Checks: read |
| Workflow runs | `GET /actions/runs` | Actions: read |

No se solicita ningún permiso `write`. Solicitar repositorios seleccionados en la instalación de GitHub App restringe el conjunto accesible. La documentación oficial recomienda seguir el encabezado `Link` para paginar [resultados REST](https://docs.github.com/en/rest/using-the-rest-api/using-pagination-in-the-rest-api). El cliente limita cada lectura a 20 páginas de hasta 100 filas. Rate limits `403/429` se reintentan hasta dos veces, con espera acotada y cancelable; el error público no incluye cuerpos de respuesta.

El cliente solo acepta HTTPS en el host exacto `api.github.com`, desactiva redirecciones y valida nuevamente cada URL `rel="next"`. La única solicitud remota `POST` es la emisión del Installation access token; no modifica el repositorio.

## Detección de relaciones Jira

Se extraen claves candidatas (`ABC-123`) de ramas, títulos de commits y títulos de PR y se comparan con tareas ya cacheadas de todas las instancias Jira configuradas. Si la misma clave existe en más de una instancia, se crea una sugerencia por tarea candidata y no se elige automáticamente. La sincronización nunca cambia una decisión existente `Confirmed` o `Dismissed`.

## Certificación real

La suite usa respuestas HTTP simuladas y SQLite temporal; no prueba por sí sola credenciales ni permisos de una cuenta real. INC-04.1 verificó parcialmente una GitHub App real, un repositorio público, la recuperación de la clave desde Windows Credential Manager, sincronización, reinicio y caché offline. El acceso real a un repositorio privado y PR/reviews/CI reales permanece pendiente; consulta `docs/verification/inc-04-github-certification.md`. Jira Cloud de INC-03.2 también está pendiente por falta de credenciales.
