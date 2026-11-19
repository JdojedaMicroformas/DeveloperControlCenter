# INC-07.1 — Certificación funcional del motor de alertas

**Resultado: COMPLETO para el alcance local certificado.** No se realizaron llamadas a Jira, GitHub, SQL Server ni otros servidores. Todo dato de negocio usado en las pruebas fue sintético y se almacenó en bases SQLite temporales exclusivas.

## Entorno y aislamiento

- Rama: `feature/INC-07-alerts-dashboard`.
- Base de trabajo al iniciar: `eb6dea7` (`inc-07-certification-fixes`). No se modificaron `main`, `develop` ni remotos.
- Las pruebas HTTP usan `TestingSqliteDatabase` para crear una carpeta temporal con nombre único, configuración de conexión explícita y host `Testing`. Cada base se elimina al terminar y se vacían los pools de SQLite.
- El host real fue `WebApplicationFactory`/TestHost; las solicitudes fueron HTTP locales. Las migraciones se aplicaron a esas bases temporales.
- No se ejecutaron comandos obtenidos de repositorios, workflows, scripts SQL ni despliegues.

## Escenarios funcionales y evidencia

Las solicitudes siguientes se ejecutaron contra TestHost. Los datos devueltos se limitaron a los registros sintéticos de cada caso.

| Área | Solicitud/acción | Resultado observado |
| --- | --- | --- |
| Ciclo de vida | `POST /api/alerts/evaluate?fullReconciliation=true` con una tarea Jira antigua en caché | Se creó un episodio; repetir evaluación mantuvo un único episodio activo. |
| Reconocimiento | `POST /api/alerts/{id}/acknowledgement` | Se conservó el episodio y quedó evento con responsable y fecha. La misma clave fue idempotente; payload distinto respondió 409. |
| Incertidumbre y resolución | Se marcó obsoleta la caché y se reevaluó; luego se aportó estado terminal fresco | `Unknown` conservó la alerta; información completa permitió resolverla. |
| Reaparición | Se reabrió la condición ya resuelta y se reconcilió | Se creó un episodio nuevo, sin sustituir el historial anterior. |
| Supresión | `POST /api/alerts/{id}/suppression`, vencimiento y posterior desaparición de condición | Justificación requerida; la condición siguió evaluándose; se registró vencimiento/retiro y la recurrencia abrió episodio nuevo. |
| Jira | Issue local antiguo vinculado a proyecto | Detectó inactividad desde caché local. No se llamó Jira. |
| GitHub | PR abierto antiguo, Check Run fallido para SHA presente, instalación offline y sincronización vencida | Detectó PR sin actividad, fallo de CI del SHA vigente y conectores offline/obsoletos. No se llamó GitHub. El control de CI previo también confirmó que un check fallido histórico no alerta cuando el último resultado del mismo SHA es exitoso. |
| Codex | Sesión abierta con revisión de checkpoint de diez días | Creó `checkpoint-stale` desde datos locales. |
| Rollout | Release sintética con política explícita QA y tres componentes: intento fallido, éxito no verificado y componente sin intento | Detectó `release-partial`, `deployment-failed` y `deployment-unverified`; despliegue declarado exitoso permaneció no verificado. Una release sin política explícita no generó alerta de rollout. |
| Comparación | QA y UAT contenían versiones declaradas distintas sin política de igualdad | No generó `environment-mismatch`; una diferencia intencional no se convirtió en alerta implícita. |
| Scripts SQL | Revisiones sintéticas pendiente, fallida y Skipped con justificación | Detectó pendiente y fallo de revisión exacta; Skipped justificado no produjo alerta. Se registró una revisión nueva después de un éxito de una revisión anterior y la nueva permaneció pendiente. No se ejecutó SQL. |
| `NotApplicable` | Evaluación unitaria de condición no aplicable/Skipped | Se contabilizó por separado; no se trató como éxito ni como fallo. |
| Reinicio | Se cerró y recreó el host sobre el mismo archivo temporal | Se recuperaron política, alerta reconocida, eventos Triggered/Acknowledged y configuración. |
| Historial | Intento de actualizar `AlertEvent` y `AlertRuleRevision` directamente | SQLite rechazó ambas modificaciones mediante triggers append-only. |
| Validación HTTP | Enum inválido, fechas invertidas, página o tamaño fuera de rango | La API devuelve 400. Conflictos de idempotencia conservan respuesta HTTP 409. |

Los casos principales están automatizados en `AlertsApiTests`; las reglas de outcome y estados desconocidos tienen cobertura unitaria. La suite de integración existente además conserva pruebas de persistencia de despliegues y ejecuciones SQL independientes del módulo de alertas.

## Rendimiento de paginación

Datos sintéticos insertados en SQLite temporal. Cada tamaño se midió con siete solicitudes HTTP a `GET /api/alerts?state=Resolved&page=1&pageSize=50`; se validó conteo total, orden descendente, filtros por regla/fecha y página 2 de 25 filas. La página devuelve/carga 50 alertas; `COUNT(*)`, filtros, `ORDER BY`, `LIMIT` y `OFFSET` se ejecutan en SQLite.

| Alertas | p50 HTTP | p95 HTTP | Working set del proceso de prueba | Cambio del heap administrado durante la muestra | Filas hidratadas por página |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 37.48 ms | 269.91 ms | 155.03 MB | +5.80 MB | 50 |
| 10,000 | 139.19 ms | 159.79 ms | 155.03 MB | −8.04 MB | 50 |
| 100,000 | 1,047.93 ms | 1,178.87 ms | 155.03 MB | +4.11 MB | 50 |

El working set es el proceso completo de TestHost y no aísla asignaciones por endpoint. El heap es una diferencia antes/después, afectada por GC; ambas métricas son referencias de esta ejecución, no un benchmark de producción. La latencia p95 sube a ~1.18 s con 100,000 filas, principalmente por conteo/ordenamiento SQLite y la carga agregada de relaciones de la página; el consumo deja de crecer con el total de episodios.

## Defectos corregidos

1. El listado materializaba todos los episodios, eventos y supresiones antes de filtrar y paginar. Ahora el conteo y la selección de página ocurren en SQLite; fechas usan `julianday()` sobre parámetros normalizados UTC, conservando comparación por instante. Solo se hidrata la página con sus relaciones.
2. Faltaban restricciones append-only para eventos y revisiones de alertas. La migración `20261120120000_AlertHistoryAppendOnly` añade triggers SQLite contra UPDATE/DELETE.
3. Los filtros HTTP aceptaban valores enum numéricos no definidos y paginación/intervalos inválidos. Ahora esos valores se rechazan antes del caso de uso.
4. El endpoint de políticas ordenaba `DateTimeOffset` en SQLite, lo que causaba `NotSupportedException`. El filtro de políticas sigue en SQLite y el orden se aplica al conjunto de políticas leído, conservando el orden UTC.
5. React Doctor encontró campos de búsqueda sin nombre accesible, parseos numéricos sin validar y búsqueda lineal de componentes seleccionados. Se añadieron nombres accesibles, validación de rango y `Set` para consulta de selección.

La prueba de migración incremental existente tenía un número de migraciones fijo; ahora compara contra el catálogo de migraciones y comprueba la presencia de la nueva migración.

## Seguridad y límites

- El `EfAlertSnapshotProvider` lee EF Core local y recibe únicamente fábrica de contexto y reloj; no depende de `HttpClient`, clientes Jira/GitHub ni conexiones de servidores.
- No se invocaron endpoints de sincronización. Las instalaciones y elementos remotos fueron filas sintéticas precargadas en SQLite temporal.
- Un valor centinela `credential=synthetic-secret` de una conexión sintética no apareció en la respuesta JSON de cobertura del dashboard; la presentación pasa por sanitización local.
- No se generaron ni usaron credenciales reales. La prueba demuestra que la respuesta evita exponer el centinela y el análisis de la ruta de evaluación confirma que no hay escritura de contenido remoto ni ejecución de comandos; no representa un monitoreo de red del sistema operativo.
- El listado de detalle incluye eventos de las alertas de la página. Si un episodio acumula un historial extraordinariamente grande, la respuesta puede crecer aunque el número de alertas esté paginado; paginación separada de eventos puede evaluarse si el uso real lo requiere.
- React Doctor reportó **92/100**, una advertencia de complejidad de control de flujo en `AlertsDashboardPage.tsx`. Los otros hallazgos iniciales desaparecieron al limitar el escaneo a los cambios contra `develop`. La descomposición de esa pantalla queda como deuda técnica no bloqueante.

## Validaciones finales

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: correcto, 0 advertencias y 0 errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-build --no-restore -m:1`: 41 unitarias y 65 de integración, **106 aprobadas**.
- `npm run build`: correcto.
- `npm run lint`: correcto.
- React Doctor `--scope changed --base develop`: **92/100**, una advertencia de complejidad indicada arriba.
- EF Core `migrations has-pending-model-changes --configuration Release --no-build`: sin cambios pendientes de modelo. La migración nueva solo añade triggers, que no cambian el snapshot de entidades.
- EF CLI 10.0.9 informa que el runtime EF Core es 10.0.13; la comprobación final termina correctamente. No se actualizó ninguna herramienta global.
- `git diff --check`: sin errores de whitespace. Git advierte que normalizará LF a CRLF en algunos archivos modificados de Windows.

