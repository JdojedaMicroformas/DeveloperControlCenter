# REL-02A.14D.2 — Corrección puntual de métricas Discovery

Fecha: 2026-11-30, America/Mexico_City. Rama `feature/REL-02-integrations-certification`. Base `ba703165bf17d24868e7ff9c7ea1155f1fdf6fdb`.

Commit funcional: `6f7c1bdd55d1c6713da51a94bdce657c46f9f80a`.

**Dictamen PARCIAL.** GH-DEF-01 queda corregido y sus siete pruebas pasan. La validación relacionada conserva un fallo intermitente de cancelación en Full. El candidato 0.1.5 queda pendiente de revisión de esa evidencia.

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
