# Integración Jira Cloud (INC-03)

## Configurar conexión

En **Jira tasks**, ingresa un nombre, sitio HTTPS `https://<sitio>.atlassian.net`, modalidad de token y API token. Para tokens scoped selecciona el Cloud ID (GUID) y para Basic Auth ingresa el correo Atlassian. La conexión valida el host antes de guardarse. El token se guarda en Windows Credential Manager; la UI limpia el campo tras guardar.

Alcances mínimos: `read:jira-work` para proyectos y tareas; `read:jira-user` para consultar `/myself` y resolver la identidad. Confirma en Atlassian la compatibilidad exacta con la modalidad de token elegida. Los permisos del usuario también limitan qué tareas aparecen.

## Lecturas y sincronización

- `GET /rest/api/3/myself` prueba conectividad e identifica la cuenta.
- `POST /rest/api/3/search/jql` obtiene las tareas asignadas/reportadas y claves vinculadas. Sigue `nextPageToken` hasta agotarlo; una repetición del cursor detiene el trabajo.
- `GET /rest/api/3/issue/{issueIdOrKey}` carga bajo demanda una clave vinculada manualmente.
- `GET /rest/api/3/project/search` actualiza el catálogo y pagina usando `startAt`/`maxResults` según su contrato.

El modo incremental consulta cambios desde el último éxito menos diez minutos. El modo completo vuelve a consultar todas las tareas visibles y marca stale registros anteriormente relevantes que ya no aparecen. Un fallo no elimina caché ni asociaciones. El programador local intenta incremental cada 15 minutos y reconciliación completa cada siete días; los errores transitorios establecen el siguiente intento y el panel presenta el estado.

## API local

Las rutas `/api/jira` gestionan conexiones, test, sincronización, proyectos Jira, tareas cacheadas y asociaciones locales. `POST /connections/{id}/sync` solo dispara una lectura remota. `PUT /issues/{id}/links` y `PUT /project-links` modifican únicamente las asociaciones SQLite.

## Seguridad y límites

- No configures tokens en archivos `.json`, env vars versionadas o consultas de soporte. No pegues credenciales en chats/checkpoints.
- Credential Manager almacena secretos bajo el usuario local actual. El nombre, sitio, Cloud ID, correo y datos de tarea sí quedan en SQLite.
- Solicitudes se limitan a HTTPS de sitios `*.atlassian.net` o gateway fijo `api.atlassian.com`, sin redirecciones automáticas.
- Jira puede devolver texto no confiable. La descripción se reduce a texto plano con longitud limitada y se renderiza como texto React.
- `401` significa credencial no válida, `403` permiso/scopes insuficientes, `429` rate limit, y errores de red conservan la caché marcada como potencialmente stale.
- El import manual requiere una clave con formato de issue key y recupera la tarea por clave; no acepta una URL Jira arbitraria.
- Nunca se hace fetch/push ni se llama Jira para crear o actualizar tareas.

## Pruebas y certificación

Los tests automatizados usan handler HTTP simulado y archivos SQLite temporales; cubren contrato, paginación, backoff, redirect, vínculos, idempotencia y recuperación offline. Para certificar contra Jira real, crea una conexión usando credenciales de lectura autorizadas, prueba `/myself` y lee una tarea permitida. Si no hay credenciales, la certificación sigue pendiente; un test simulado no la sustituye.
