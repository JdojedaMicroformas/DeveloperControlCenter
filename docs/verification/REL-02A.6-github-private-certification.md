# REL-02A.6 — Certificación GitHub con repositorio privado

**Dictamen consolidado REL-02A: PARCIAL**

**Fecha:** 2026-11-24 UTC

**Rama:** `feature/REL-02-integrations-certification`

**HEAD base:** `e64320f83f4c90dc7284f446fc14fc7e5707d790`

## Preparación

- Rama y árbol verificados; no había cambios antes de la prueba.
- Se encontró activa la instancia 0.1.2: PID 19576, listener `127.0.0.1:5191`; `/health` devolvió HTTP 200.
- Test Access en esa instancia retornó una lista de un repositorio público y cero privados. El conector conserva installation tokens en memoria mientras falten más de cinco minutos para su expiración, así que el resultado podía usar un token emitido antes.
- El usuario cerró esa instancia desde la bandeja. Se verificaron la salida del PID y la liberación del puerto. Se inició la misma versión 0.1.2 (PID 56864), con la misma ruta Personal, para obtener un token nuevo en un proceso limpio; `/health` volvió a responder HTTP 200.
- El respaldo REL-02A.4 existe y conserva el SHA-256 `70835B2F1C0ED3D08B80F5FB5469C87D9B8F1713B29CAC66ED494F9EEEA45277`.
- No se modificaron credenciales ni permisos de GitHub App.
- El usuario confirmó visualmente que el frontend de DCC muestra solo el repositorio público.

## Resultado de Test Access

Se ejecutó Test Access por el flujo local de DCC. En el proceso limpio, la autenticación terminó correctamente en 12.29 segundos y mantuvo estado `Connected`. Al empezar el proceso, el cache de tokens en memoria estaba vacío; por ello el flujo generó un JWT y obtuvo un token de instalación nuevo antes de consultar los repositorios. La respuesta autenticada volvió a contener **un repositorio público y cero privados**. Los nombres e IDs se omitieron.

El estado local confirmó una instalación conectada, `RepositoryCount=1`, una entrada pública en la caché y ninguna privada. `LastTestedAtUtc=2026-11-24T06:35:33.0855878Z`; la última sincronización exitosa previa permaneció en `2026-11-24T06:15:35.4371951Z`. No se ejecutó Sync en A.6.

## Matriz de evidencia

| Capacidad | Resultado esperado | Resultado obtenido | Tipo | Estado | Observaciones |
|---|---|---|---|---|---|
| Instancia Personal 0.1.2 | Usar host existente y reiniciarlo para renovar token | PID 19576 cerrado por el usuario; PID 56864 iniciado, loopback 5191, HTTP 200 | Real | APROBADO | Misma instalación y ruta Personal; ningún cierre forzado. |
| Recuperar GitHub App y credencial | Test Access con token recién generado | `Connected`; la consulta autenticada terminó en 12.29 s | Real | APROBADO | El proceso nuevo no tenía token cacheado. No se expuso ni alteró la clave. |
| Repositorio privado autorizado | Aparecer en la lista devuelta por la instalación | Tras token nuevo, 1 público y 0 privados | Real | NO VERIFICADO | No se puede determinar si falta seleccionar el repo privado en esta instalación o si el registro local corresponde a otra instalación. |
| Ramas y commits del privado | Sincronizar datos privados autorizados | No se ejecutó Sync porque el privado no apareció tras renovar el token | Real | NO VERIFICADO | No se repitió Sync del repositorio público ya certificado en A.5. |
| PR y estados | Recuperar estados de PR | No disponible sin el repo privado | Real | NO VERIFICADO | No se generaron PR artificiales. |
| Reviews | Recuperar estados de review | No disponible sin PR del repo privado | Real | NO VERIFICADO | No se generaron reviews artificiales. |
| Checks, statuses y CI | Recuperar resultados del privado | No disponible sin el repo privado | Real | NO VERIFICADO | No se ejecutaron workflows ni se generaron checks. |
| Paginación privada | Continuar cuando haya páginas siguientes | Sin consulta privada; la paginación pública no tuvo página siguiente en A.5 | Real | NO VERIFICADO | El comportamiento paginado simulado sigue aprobado en la suite automatizada A.5. |
| Permisos efectivos | Confirmar permisos concedidos para instalación/repositorio | El flujo local no expone el detalle y no se consultó otro endpoint | Real/documental | NO VERIFICADO | No se cambiaron permisos. |
| Idempotencia y cache | Sin duplicados y persistencia | Evidencia de dos syncs y reinicio en A.5; A.6 confirma una entrada pública y ninguna privada | Real previo | APROBADO para el dataset público | No se repitieron pruebas ya aprobadas. |
| Escrituras remotas | Ninguna escritura de negocio | Solo Test Access; no se ejecutó Sync en A.6 | Real/código | APROBADO | No hubo cambios remotos. El intercambio de token usa POST protocolario; las consultas de datos son GET. |
| Integridad y secretos | SQLite íntegra, sin secretos visibles | `integrity_check=ok`, 0 FK, 14 migraciones; 1 instalación, 1 repositorio y 4 elementos. 0 columnas de esquema con campos secretos; 0 coincidencias de patrones de credencial en respuestas locales | Real | APROBADO | Snapshot consistente por SQLite Online Backup API en memoria; no se creó archivo de respaldo nuevo. |

## Decisión y continuación

No se llamó a Sync porque el repositorio privado no figuraba en la lista devuelta por Test Access. La causa no se infiere ni se corrigen permisos automáticamente. Para continuar A.6, comprobar en GitHub que ese repositorio está seleccionado para la **misma instalación** que DCC ya tiene configurada. Después ejecutar nuevamente Test Access; cuando el listado autenticado incluya el repositorio privado, se podrá sincronizar únicamente la lista autorizada y certificar los datos que realmente existan.

El conector local conserva el token de instalación en memoria; el token solo se renueva cuando queda a cinco minutos de expirar. GitHub documenta que un installation access token expira después de una hora ([documentación de GitHub](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-an-installation-access-token-for-a-github-app)). Al reiniciar 0.1.2 se vació esa caché de proceso y Test Access volvió a devolver la misma lista sin repositorio privado. El usuario confirmó visualmente que el frontend muestra solo el repositorio público.

La suite GitHub automatizada de A.5 continúa como evidencia separada (19/19 aprobadas; dos regresiones 2/2). No se repitieron en A.6. No se inició REL-02B.

La primera instancia (PID 19576) se cerró manualmente. Tras las consultas, se confirmó activo el PID 56864 en loopback. En la verificación final ese PID y el listener ya no aparecían, pero el log no contiene un `shutdown-complete` posterior al último `ready`; por ello el modo de cierre final queda sin verificar. No se usó terminación forzada.
