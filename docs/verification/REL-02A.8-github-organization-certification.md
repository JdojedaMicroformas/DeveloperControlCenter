# REL-02A.8 — Certificación GitHub corporativa

- **Dictamen:** PARCIAL
- **Fecha:** 2026-11-24 (hora local America/Mexico_City)
- **Rama:** `feature/REL-02-integrations-certification`
- **HEAD de inicio:** `4fb572bd9a5f3f84b156785e26db5d4153202fb9`

## Preparación y respaldo

- El árbol Git estaba limpio al inicio; `main` y `develop` no se modificaron.
- DCC 0.1.2 se inició en el perfil Personal normal de Windows. La ruta efectiva fue `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; `Database__PersonalPath` no estaba configurada como variable de entorno.
- `/health` devolvió HTTP 200 y el listener era `127.0.0.1:5191`.
- Antes de consultar GitHub, DCC estaba cerrado y el puerto libre. Se creó un respaldo consistente con SQLite Online Backup API en `%LOCALAPPDATA%\DeveloperControlCenter\backups\personal-before-REL-02A8-5aa936304e43424fb9c945fd0c4014ae.db`.
- Respaldo: SHA-256 `DB5D6556D7FB9E51D62607CA37F9C707CDAE1DDA60F5A07F64F5286EBE15FC2B`, 1,069,056 bytes, `integrity_check=ok`, cero filas en `foreign_key_check` y 14 migraciones. El hash se calculó con lectura local después de cerrar la conexión SQLite. El respaldo previo de REL-02A.4 también existe y no fue modificado.
- No se consultó, imprimió ni exportó ningún secreto de Credential Manager.

## Acceso GitHub

Se encontraron dos instalaciones locales con identidades App/Installation distintas: una con un repositorio y la instalación corporativa autorizada con 275. Test Access se ejecutó por el endpoint normal de DCC para la cuenta corporativa; HTTP 200, estado `Connected`, `RepositoryCount=275`. La respuesta de repositorios indicó 0 públicos y 275 privados. No se imprimieron propietarios, nombres ni IDs de repositorio. La duración de esta solicitud no se capturó.

La autenticación satisfactoria demuestra que el flujo encontró la credencial correspondiente en Credential Manager y la usó sin revelar su valor. La segunda instalación no se probó remotamente en esta ejecución; su aislamiento de credenciales y su sincronización independiente quedan NO VERIFICADOS. Los permisos efectivos de la App tampoco son expuestos por el flujo local y permanecen NO VERIFICADOS.

Test Access actualizó metadatos locales de los repositorios devueltos. Esto no fue una sincronización de ramas, commits o PR. No se ejecutaron operaciones de escritura de negocio ni se llamó al endpoint de sync.

El cliente solicita `/installation/repositories?per_page=100` y recorre enlaces `next` con un máximo de 20 páginas. El resultado real de 275 repositorios demuestra paginación del listado de instalaciones (al menos tres páginas, inferido del tamaño de página y el conteo); no hubo captura del número de páginas ni se verificó paginación de ramas, commits, PR, reviews o checks.

## Sincronización autorizada

La API de DCC solo ofrece `POST /api/github/installations/{id}/sync`. El servicio toma la instalación completa y recorre sus repositorios; no permite seleccionar un subconjunto. Se informó esta limitación y el usuario autorizó expresamente un sync global de solo lectura para los 275 repositorios corporativos que entonces reportaba la instalación. No se hicieron escrituras de negocio en GitHub.

| Ejecución | HTTP | Repositorios | Elementos procesados | Duración | `IsStale` |
|---|---:|---:|---:|---:|---|
| 1 | 200 | 275 | 5,403 | 1,720.8 s (28m 40.8s) | true |
| 2 | 200 | 276 | 5,409 | 1,566.6 s (26m 06.6s) | true |

En ambas respuestas DCC devolvió mensaje de sincronización parcial. El segundo recorrido observó un repositorio más y seis elementos procesados adicionales que el primero. La caché final contiene 276 repositorios corporativos, todos privados, 5,409 elementos y 8 repositorios con error/stale. No se atribuye el cambio de conteo a una causa sin evidencia; no se modificó la instalación desde DCC. La instalación quedó en estado `Error`, sin `LastSuccessfulSyncAtUtc`. La aplicación no expone códigos HTTP por cada repositorio fallido: el error almacenado es genérico, por lo que no puede distinguirse si cada fallo fue 403, 404, 429 o 5xx.

La caché final incluye 899 ramas, 2,175 commits, 547 PR (24 abiertos, 12 cerrados y 511 fusionados), 23 reviews, 28 commit statuses, 847 Check Runs y 890 Workflow Runs. Entre checks/statuses/workflows se observaron 1,067 estados `success` y 563 `failure`; no se observaron estados pendientes en esos registros. Son datos de caché obtenidos por sync real, no una confirmación del estado remoto actual. No se descargó código fuente.

La segunda ejecución procesó seis elementos más que la primera (cinco ramas y un commit en los conteos agregados). La base final tiene 5,409 elementos y cero claves duplicadas en el índice `(GitHubRepositoryId, Kind, ExternalKey)`. Esto no demuestra una reproducción byte a byte del mismo dataset, pues los conteos cambiaron entre recorridos; sí demuestra que no quedaron duplicados de clave. No se inicia una tercera sincronización.

La caché quedó segregada por las dos identidades locales: instalación corporativa con 276 repositorios privados y 5,409 elementos; otra instalación con 1 repositorio público y 4 elementos. Las asociaciones por InstallationId se conservaron separadas en el snapshot SQLite. El acceso remoto independiente de la otra instalación no se volvió a probar, así que no se certifica su credencial de forma independiente.

El consumo de memoria observado después del sync fue 190.8 MB de working set del launcher; es una muestra posterior, no un pico. No se capturó el rate limit restante ni el número exacto de páginas. Las consultas a la lista de instalaciones, con `per_page=100`, recorrieron varias páginas al recibir 275 repositorios inicialmente; la paginación de los recursos por repositorio no se certifica separadamente.

## Persistencia y seguridad

Después de los dos recorridos, un snapshot coherente creado con SQLite Online Backup API en memoria verificó `integrity_check=ok`, cero filas en `foreign_key_check` y las mismas 14 migraciones. Se observaron dos instalaciones con identidades App/Installation distintas. No se hallaron columnas de credenciales en el esquema de instalaciones, patrones conocidos de token/PEM en texto cacheado ni patrones en el log de inicio. Las claves y tokens no fueron leídos ni exportados.

El snapshot en memoria y el API local mostraron 0 claves de elemento duplicadas. La integración solo envía GET para datos de GitHub; POST se utiliza para emitir el installation token y el POST local de DCC dispara el sync. No se crearon PR, commits, reviews, workflows ni cambios de permisos.

Después del segundo sync, el usuario cerró DCC 0.1.2 desde la bandeja. Se comprobó que no quedaran procesos launcher ni listener en 5191; el último evento del log fue `shutdown-complete`. El lock exclusivo de la base pudo adquirirse y liberarse sin forzarlo. Se reinició la misma instalación con la ruta Personal documentada, sin override de entorno. `/health` respondió HTTP 200 desde `127.0.0.1:5191`, propiedad del nuevo PID. El API recuperó dos instalaciones; la corporativa conservó estado `Error`, conteo de 276, caché con 276 repositorios/5,409 elementos y 8 stale; la otra conservó su instalación y conteo de 1 repositorio. No se ejecutó otro sync. Esto confirma recuperación de la caché tras reinicio.

El usuario revisó la pantalla GitHub después de la reapertura y confirmó que coincide con los resultados observados; no se compartieron nombres ni capturas. Codex no controló el navegador directamente. Tras el reinicio se creó otra snapshot SQLite en memoria y solo lectura: `integrity_check=ok`, cero filas en `foreign_key_check`, 14 migraciones, 5,413 elementos totales (5,409 corporativos y 4 en la otra instalación) y cero claves duplicadas. DCC permanece activo después de la reapertura, PID 40620 con listener loopback y `/health` 200; no se realizó un cierre adicional porque el ciclo de cierre/reinicio ya se validó y el usuario puede seguir usando la aplicación.

## Matriz de resultados

| Capacidad | Evidencia | Estado |
|---|---|---|
| Perfil y health de DCC 0.1.2 | SQLite Personal identificada; HTTP 200; listener loopback | APROBADA |
| Respaldo previo | Online Backup API, integridad `ok`, cero FK, 14 migraciones y SHA-256 registrado | APROBADA |
| Instalaciones separadas | Snapshot por InstallationId: corporativa 276 repositorios/5,409 elementos; otra 1/4. Pares App/Installation distintos | APROBADA para separación de caché; autenticación independiente de la otra instalación NO VERIFICADA |
| Credencial corporativa | Test Access real HTTP 200 y estado `Connected`; el secreto no fue leído ni expuesto | APROBADA |
| Repositorios corporativos privados | Test Access: 275 (0 públicos); sync 1: 275; sync 2 y snapshot final: 276 (0 públicos) | APROBADA para acceso/listado; conteo cambió entre recorridos |
| Paginación del listado de instalaciones | Resultado real de 275; cliente pagina con `per_page=100`; número exacto de páginas no capturado | APROBADA con alcance limitado |
| Permisos efectivos | No aparecen en el DTO/flujo local; no se consultó endpoint adicional ni se cambiaron permisos | NO VERIFICADA |
| Ramas, commits, PR, reviews, checks, statuses y Actions | Sync real: 899 ramas, 2,175 commits, 547 PR, 23 reviews, 847 checks, 28 statuses y 890 workflows | APROBADA para datos devueltos; 8 repositorios stale y el sync global parcial |
| Sync limitado a tres repositorios | Endpoint sincroniza toda la instalación y carece de filtro por repo | FALLIDO como capacidad de delimitación; usuario autorizó alcance global |
| Sync global de instalación | Dos recorridos: 275/5,403 y 276/5,409; ambos HTTP 200 con `IsStale=true` | PARCIAL; estado `Error`, 8 repositorios con error y sin última sync exitosa |
| Idempotencia y duplicados | Base final 5,409 elementos, cero claves duplicadas; conteos variaron +6 (5 ramas, 1 commit) | APROBADA sin duplicados; dataset cambió, no es replay idéntico |
| Sin escrituras remotas de negocio | Revisión de código y sync real; datos GitHub mediante GET; no se crearon ni modificaron recursos | APROBADA |
| Interfaz visual y mensajes | Usuario confirmó que la sección GitHub coincide con lo observado; no se compartieron capturas/nombres. Codex no automatizó navegador. | APROBADA MANUAL CON ALCANCE |
| Rendimiento y rate limit | 28m40.8s/26m06.6s; muestra de memoria 190.8 MB; 429/retry-after exactos no visibles | PARCIAL; sin límite restante ni paginación exacta |
| Persistencia tras reinicio | Cierre normal confirmado; nueva instancia HTTP 200 recuperó instalaciones y caché (276 repos/5,409 items, 8 stale); snapshot posterior `ok`, 0 FK, 14 migraciones | APROBADA |

## Siguiente paso

REL-02A se mantiene PARCIAL: los dos syncs devolvieron ocho repositorios stale y la integración no expone detalle de permisos efectivos ni códigos por repositorio fallido. No se ejecutó una tercera sincronización. DCC quedó activo para que el usuario continúe utilizándolo.
