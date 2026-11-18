# INC-03.1: estabilización y certificación

## React Doctor

Comando final: `npx -y react-doctor@latest . --verbose --scope changed` desde `src/frontend`.

El escaneo inicial de todos los módulos registró 13 warnings (score API no disponible durante ese primer análisis). Se confirmaron y corrigieron:

| Hallazgo | Severidad práctica | Archivo y causa | Corrección |
| --- | --- | --- | --- |
| Complejidad de render en `App` | Media, mantenimiento | `src/App.tsx`: navegación, ramas y overview en un solo componente | Se separaron navegación, selector de sección y overview en componentes pequeños. |
| Inicializador de estado en cada render | Baja, rendimiento | `WorkSessionsPage.tsx`: `useState(emptyContent())` construía un objeto aunque React descartara el valor | Se pasó `emptyContent` como inicializador lazy. |
| `Array.includes` dentro del mapeo de repositorios | Baja, rendimiento | `WorkSessionsPage.tsx`: cada repositorio recorría la lista de IDs seleccionados | Se usa un `Set` memoizado para consulta constante. |
| Dos botones sin tipo explícito | Baja, comportamiento | `WorkSessionsPage.tsx`: botones de enviar podían depender del tipo HTML implícito | Se indicó `type="submit"` o `type="button"` en los controles afectados. |
| Clave basada en índice | Media, integridad de UI | `WorkSessionsPage.tsx`: lista de evidencias podía reordenarse con índice inestable; la respuesta API no exponía la identidad de evidencia | El API ahora devuelve `WorkEvidence.Id` y React usa ese ID como clave. |
| Complejidad de `JiraPage` | Media, mantenimiento | `JiraPage.tsx`: formulario, filtros, listado, detalle y asociaciones estaban juntos | Se extrajeron componentes de estado, sidebar, filtros, lista, detalle y asociaciones. |
| Dos controles sin nombre accesible | Media, accesibilidad | `JiraPage.tsx`: controles de descartar alerta mostraban únicamente `×` | Se añadieron `aria-label` específicos para descartar alerta o aviso. |
| Cuatro botones Jira sin tipo explícito | Baja, comportamiento | `JiraPage.tsx`: botones de formularios podían enviar el formulario equivocado | Se declaró explícitamente `type="submit"` en los cuatro formularios. |

El resumen anterior de INC-03 había mostrado los primeros seis casos (incluidos dos botones). El escaneo completo halló además los siete casos Jira detallados arriba. Se revisaron los puntos de código para confirmar que las correcciones preservan la operación de guardar, importar, asociar y navegar.

Resultado final: **100/100, 0 issues** en el alcance completo (`--scope full`, 10 archivos escaneados). Un análisis inicial usó `--scope all`, opción no soportada por la versión ejecutada, y fue descartado; la API de puntuación tuvo timeout en ese primer análisis, pero respondió en el escaneo final.

## Auditoría de dependencias

- Fuentes NuGet habilitadas: `https://api.nuget.org/v3/index.json` y `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages\`.
- Con la conectividad de red aprobada para esta auditoría, `dotnet restore DeveloperControlCenter.sln --force-evaluate -p:NuGetAudit=true -p:NuGetAuditMode=all` completó sin `NU1900`.
- `dotnet list DeveloperControlCenter.sln package --vulnerable --include-transitive`: ningún paquete vulnerable en los proyectos, incluyendo transitivos.
- `npm audit --json`: cero vulnerabilidades (0 info, low, moderate, high y critical); 97 paquetes totales reportados en metadata (4 prod, 94 dev y 73 opcionales, los grupos se solapan).
- No se actualizaron dependencias.
- `dotnet ef` global está en 10.0.9 mientras EF Core/runtime está en 10.0.13. EF muestra advertencia de versión de herramientas; migración/modelo se valida por separado. No se actualizó la herramienta global.

La revisión del flujo también encontró que el scheduler solo elegía conexiones `Connected`, por lo que `Offline`, `RateLimited` y errores transitorios no se reintentaban aunque tuvieran fecha de siguiente intento. Ahora reintenta esos cuatro estados cuando venció `NextSyncAtUtc`; credenciales inválidas, permisos insuficientes y redirecciones bloqueadas requieren intervención y siguen fuera del reintento automático. El test de integración Jira valida desconexión, caché y recuperación al volver a estar online.

## Procedimiento de certificación Jira Cloud real

La búsqueda local de Credential Manager no encontró un target `DeveloperControlCenter:Jira:*`; no hay credenciales configuradas. La certificación queda **pendiente**. No se usaron tokens simulados para reportarla como aprobada.

Cuando un operador autorizado disponga de un token de lectura:

1. En la pantalla **Jira tasks**, crea la conexión con sitio HTTPS, modalidad correcta, Cloud ID/correo cuando corresponda y token. No coloques el token en código, archivos, terminal, logs ni checkpoint.
2. Pulsa **Test connection**. Verifica estado `Connected`, hora de prueba y la identidad devuelta por Jira `GET /rest/api/3/myself`.
3. Importa por clave una tarea autorizada. Compara clave, resumen, proyecto y estado contra Jira; esto ejercita `GET /rest/api/3/issue/{issueIdOrKey}`.
4. Pulsa **Sync now** y **Full reconcile**. Registra fecha, cantidad leída y estado. Para certificar paginación real, el usuario de prueba debe tener más de 100 tareas visibles; compara la cantidad total cacheada y verifica que el recorrido termine sin duplicados. El cliente sigue `nextPageToken` en `POST /rest/api/3/search/jql`.
5. Asocia una tarea a un proyecto, repositorio y sesión locales. Abre el detalle y confirma las asociaciones; el test de integración también verifica idempotencia y que una repetición no cree filas duplicadas.
6. Tras sincronizar, desconecta temporalmente la red desde Windows. Reinicia la API y confirma que la caché sigue disponible y marcada como stale/offline. Restaura la conexión y sincroniza otra vez; el scheduler también reintenta estados offline transitorios en el próximo intervalo debido.
7. Comprueba que la respuesta de conexiones no contiene token, la tabla `JiraInstances` no tiene columnas de token y los logs/UI no muestran el secreto. El API guarda el token en Windows Credential Manager.

No guardes el valor del token en evidencia. El registro de certificación debe incluir únicamente fecha, modalidad (sin secreto), éxito/fracaso, conteos y un identificador de prueba redactado.
