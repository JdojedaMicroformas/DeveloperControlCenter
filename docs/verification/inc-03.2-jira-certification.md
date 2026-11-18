# INC-03.2: certificación de Jira Cloud

## Estado inicial

- Rama: `feature/INC-03-jira`.
- HEAD al iniciar: `f0985817f1e017f0feee5bb88dfad02b0f3aab9f`.
- Árbol al iniciar: limpio.
- No se hizo checkout, merge, push ni cambio de remotos.
- No se encontró ningún destino `DeveloperControlCenter:Jira:*` en Windows Credential Manager.
- No se encontró base SQLite local (`.db`, `.sqlite`, `.sqlite3`) dentro del repositorio.
- La configuración versionada solo define una ruta SQLite local; no contiene URL Jira ni credenciales.
- El modelo/migración Jira contiene metadatos y caché, sin columna de token. El adaptador usa Windows Credential Manager para secretos.

Por lo anterior, las fases de lectura real están **BLOQUEADO_POR_CREDENCIALES**. No se inició una conexión Jira, no se intentó acceder a ningún sitio externo y no se usaron mocks para declarar aprobada una certificación real.

## Inspección de implementación

- `/myself`: `GET` al endpoint REST v3 del sitio o del gateway Atlassian.
- Incidencias: `POST /rest/api/3/search/jql`, con `nextPageToken`; el endpoint heredado `/search` no aparece en la implementación.
- Proyectos: `GET /rest/api/3/project/search` con `startAt` y `maxResults`.
- Incidencia directa: `GET /rest/api/3/issue/{issueIdOrKey}`.
- El transporte deshabilita redirecciones automáticas, limita reintentos a cuatro intentos y acota `Retry-After` a dos minutos.
- Llamadas remotas solo GET más POST de búsqueda de lectura. Los PUT/DELETE en `JiraEndpoints` modifican únicamente enlaces o configuración SQLite local.
- La sincronización persiste por `(JiraInstanceId, ExternalIssueId)` mediante upsert. El scheduler conserva los intervalos existentes y considera estados Connected, Offline, RateLimited y Error cuando vence `NextSyncAtUtc`.
- Los mensajes de error son sanitizados y no incluyen el cuerpo remoto. La respuesta de conexión no expone `ApiToken`.

## Matriz de certificación

| Caso | Estado | Evidencia / alcance |
| --- | --- | --- |
| Credenciales reales válidas y `GET /myself` | **BLOQUEADO_POR_CREDENCIALES** | Falta conexión autorizada en Credential Manager. |
| Credenciales inválidas o token revocado contra Jira real | **BLOQUEADO_POR_CREDENCIALES** | No se probaron credenciales reales ni se revocó ninguna cuenta. El contrato HTTP contiene manejo controlado de 401, pero esta sesión no afirma certificación real. |
| Jira real inaccesible | **BLOQUEADO_POR_CREDENCIALES** | No se interrumpió la red del operador ni se ejecutó una llamada real. El test SQLite usa fallo de transporte simulado y verifica caché/recuperación. |
| 429 y `Retry-After` real | **BLOQUEADO_POR_CREDENCIALES** | No se provocaron límites de una cuenta real. El test HTTP controlado verifica un 429 con `Retry-After: 0` y reintento. |
| HTTP 5xx real | **BLOQUEADO_POR_CREDENCIALES** | Sin llamada real. El cliente implementa reintento limitado; no se forzó un error al servicio. |
| Lectura real de proyectos y metadatos | **BLOQUEADO_POR_CREDENCIALES** | No se consultó Jira. El contrato simulado valida `startAt`, total, ID, clave y nombre. |
| Proyectos reales sin acceso / lista legítimamente vacía | **BLOQUEADO_POR_CREDENCIALES** | Requiere permisos y datos Jira del operador; ninguna respuesta vacía real fue interpretada. |
| Búsqueda real, filtros y campos opcionales | **BLOQUEADO_POR_CREDENCIALES** | El test de contrato valida solicitud JQL, cursor; los datos reales no se leyeron. |
| Paginación real completa (`nextPageToken`) | **BLOQUEADO_POR_CREDENCIALES** | Se requiere una cuenta de prueba con más de 100 tareas visibles. La paginación simulada y guardia de cursor repetido permanecen cubiertas por pruebas locales. |
| Primera/segunda sincronización real sin duplicados | **BLOQUEADO_POR_CREDENCIALES** | No se poblaron datos reales. La prueba SQLite ejecuta dos reconciliaciones simuladas y confirma un issue persistido. |
| Asociación local real con datos Jira autorizados | **BLOQUEADO_POR_CREDENCIALES** | La UI requiere una tarea cacheada real. Las asociaciones, repetición y persistencia están cubiertas en SQLite temporal. |
| Recuperación después de reinicio real | **BLOQUEADO_POR_CREDENCIALES** | No existía caché real. La integración temporal cierra/recrea el host y recupera la caché simulada. |
| Ausencia de secreto en SQLite/API | Aprobado por inspección y prueba aislada | El test API/SQLite afirma ausencia del token en la respuesta y columnas de credencial. No se inspeccionó ni imprimió ningún token local. |
| Operaciones remotas de solo lectura | Aprobado por inspección de código | Métodos remotos son GET para consultas e `HttpMethod.Post` exclusivamente a `search/jql`; cambios locales usan SQLite. |

Los estados marcados como bloqueados no se sustituyen por resultados simulados. Las pruebas existentes sirven como verificación del comportamiento local, no como evidencia de acceso, scopes, permisos o compatibilidad de la cuenta Atlassian real.

## Validaciones reproducibles realizadas

- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: aprobado, 0 advertencias y 0 errores.
- `dotnet test DeveloperControlCenter.sln --no-restore -m:1`: 28 unitarias y 32 integración aprobadas.
- `npm run build`: aprobado.
- `npm run lint`: aprobado.
- `npx -y react-doctor@latest . --verbose --scope full`: 100/100, 0 issues, 10 archivos escaneados.
- `dotnet ef migrations has-pending-model-changes --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --no-build`: sin cambios de modelo. Sigue la advertencia conocida EF tools 10.0.9/runtime 10.0.13.
- `git diff --check`: aprobado.

## Procedimiento pendiente para el operador

1. Iniciar API y Vite según [README](../../README.md), abrir **Jira tasks** y crear la conexión con la modalidad correcta. Ingresar el token directamente en el formulario; nunca en chat, terminal, código, archivos o evidencia. El guardado usa Windows Credential Manager.
2. Seleccionar **Test connection**. Confirmar estado `Connected` y respuesta de `/myself`; registrar solo fecha, modalidad y resultado sanitizado.
3. Importar una issue key autorizada. Confirmar en la UI clave, título, proyecto y estado frente a Jira sin copiar descripción o datos personales al informe.
4. Ejecutar sincronización incremental y reconciliación completa. Para probar paginación, usar una cuenta autorizada con más de 100 issues visibles; verificar que acaba el cursor y no aparecen duplicados. La prueba debe ser de lectura.
5. Asociar la issue a un proyecto, repositorio y sesión de prueba local. Confirmar los IDs locales y la persistencia.
6. Probar offline solo con coordinación del operador: iniciar tras una sincronización exitosa, desconectar la red de prueba, confirmar caché y estado offline, restaurar conectividad y dejar que la sincronización manual o el scheduler recupere. No revocar tokens ni provocar rate limits en una cuenta real.
7. Reiniciar la aplicación; confirmar caché y reanudación del scheduler. Verificar que no aparecen secretos en logs ni respuestas. Guardar conteos e IDs técnicos redactados, nunca el token ni contenido personal.

Al completarse este procedimiento con credenciales autorizadas, añadir los resultados reales y sanitizados al registro de certificación. Hasta entonces, el resultado global de certificación Jira real permanece **BLOQUEADO_POR_CREDENCIALES**.
