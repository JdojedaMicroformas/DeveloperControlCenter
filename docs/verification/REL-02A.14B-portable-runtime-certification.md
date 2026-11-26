# REL-02A.14B — certificación funcional del paquete portable 0.1.3

**Dictamen: PARCIAL — upgrade bloqueado por fallo observado durante la promoción SQLite.** La instalación nueva de 0.1.3 y el arranque/cierre de 0.1.2 pasaron sus comprobaciones HTTP. La actualización 0.1.2→0.1.3 no llegó a readiness. Se detuvo la certificación sin intentar reparar ni repetir el upgrade.

## Línea base y seguridad

- Rama: `feature/REL-02-integrations-certification`.
- HEAD al ejecutar: `d4cbccfe2db0680bd65017871cc3fe84bbe74212`; `main` y `develop` no se modificaron.
- 0.1.2: SHA-256 `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
- 0.1.3: SHA-256 `756CF6FA33999EB96747004057FF189E2B7967A142D4F28FCF23D8F501B1C5CC`.
- Los paquetes se extrajeron en una carpeta GUID bajo `%TEMP%`, fuera del repositorio. El runner fijó `Database__Profile=Personal` y rutas absolutas SQLite distintas de la base Personal predeterminada solo en el entorno de cada proceso.
- No se configuraron credenciales ni se hicieron llamadas GitHub/Jira intencionales. No se accedió a SQLite Personal ni a Credential Manager.
- Evidencia de consola y resumen JSON redactado: `.artifacts/rel-02a-14b/manual-evidence-92eaa3117a3a4281bcb954099164fb85/`. Los archivos SQLite temporales, backup y staging se conservaron bajo `%TEMP%`; no se eliminaron.

## Resultados observados

| Escenario | Resultado | Evidencia |
|---|---|---|
| Hash e integridad de archivos ZIP | APROBADO | Ambos hashes coinciden con la línea base; extracción de 434 entradas 0.1.2 y 436 entradas 0.1.3. |
| PORT-03 — arranque 0.1.2 para preparar SQLite anterior | APROBADO | PID 35736; listener `127.0.0.1:5191`; `/health`, `/`, asset JS y `/api/projects/` respondieron HTTP 200. El proceso cerró desde Exit; puerto libre y evento `shutdown-complete`. |
| PORT-03 — proyecto sintético en 0.1.2 | APROBADO | POST `/api/projects/` respondió HTTP 201; ID `d281ab3f-89cf-406f-9495-f67e1c75570a`. |
| PORT-01 — instalación nueva 0.1.3 | APROBADO | PID 23144; listener exclusivamente observado en `127.0.0.1:5191`; `/health`, `/`, asset JS y `/api/projects/` HTTP 200. POST sintético HTTP 201; ID `95690ed8-e0fa-4a03-beb4-f7e923401beb`. Cierre normal con puerto libre y `shutdown-complete`. |
| PORT-03 — migración 0.1.2→0.1.3 | FALLIDO | PID 31332 terminó antes de `/health`. `launcher-startup.jsonl` registra `startup-failed`, etapa `host-start`, componente `SQLite migration promotion`, excepción `System.InvalidOperationException`; después registra `shutdown-failed` con tipo `Microsoft.Data.Sqlite.SqliteException` y `shutdown-complete`. No se observó respuesta HTTP ni readiness. |
| Cierre del intento de migración | APROBADO en ciclo de proceso | El log marca `hostStarted=false`, `hostReady=false`, `sqliteLockHeld=false` al completar shutdown; `netstat` no mostró listener en 5191 después del fallo. No se forzó ningún proceso. |
| Integridad, claves foráneas y conteos de migración en las SQLite temporales | NO VERIFICADO | `sqlite3.exe` no estaba disponible en PATH; el runner no incorporó una API de inspección SQLite externa. No se ejecutaron PRAGMA ni se afirma que la migración haya llegado a 19. |
| Backup y rollback compatible 0.1.2 | NO EJECUTADO | El fallo de promoción obliga a detener el flujo antes de probar rechazo/recuperación. |
| Segunda instancia, Host/Origin y revisión visual de módulos | NO EJECUTADO | No se realizaron dentro de esta corrida. El usuario operó Exit en las etapas que sí arrancaron; esto no equivale a certificar toda la UI. |

Los hashes observados al detenerse fueron: base de upgrade `083ee2116a95c43aee331b2fa38523c0da345f3019061593c2ce545d7c655c87`; backup `ae7c21af6e94c6bd83b7f2fc40fe896f3f56b6316207a14fdd29bb18c2138b92`; staging `a3f517ba1bd7e4129f4151a35c7f344490e941e0b3e38fb626e1fe26bdba6a6b`. El backup y la base tienen bytes diferentes; esto no demuestra corrupción ni integridad lógica. La carpeta conserva la base, el backup con sidecars y el staging con sidecars. No se cambió, restauró ni abrió de nuevo ninguno de esos archivos.

## Causa y límite del diagnóstico

La causa confirmada es un fallo durante la **fase de promoción** del esquema migrado; no se puede atribuir con la evidencia actual a una instrucción exacta (`File.Replace`, detección de sidecars u otra operación de esa fase). El log del launcher omite deliberadamente mensajes de excepción y cadenas que pudieran contener datos sensibles. El staging se creó y conservó; el host no quedó listo. El evento posterior de SQLite durante el cierre también requiere investigación, pero no se interpreta como corrupción.

**Acción:** detener los escenarios de upgrade, rollback y nuevas escrituras sobre estas bases. Conservar íntegros base, backup, staging y logs bajo `%TEMP%`. Diagnosticar la promoción en un fixture descartable y obtener una excepción segura/categorizada antes de reanudar. No usar la base Personal como reproducción.

## Criterios todavía pendientes

- PRAGMA `integrity_check`, `foreign_key_check` y conteos exactos de 14/19 migraciones en las bases temporales.
- Backup online validado y rollback desde una copia compatible de 0.1.2.
- Rechazo seguro de 0.1.2 ante una base migrada a 19, una vez que la migración pueda completarse en un fixture aislado.
- Persistencia verificada comparando el mismo ID al reiniciar 0.1.3; la corrida se interrumpió antes de ese punto para el upgrade.
- Segunda instancia, Host/Origin y revisión visual de todos los módulos.

No se regeneró ni modificó ninguno de los ZIP. No se repitieron las 189 pruebas ni el benchmark, conforme al alcance. No se corrigió código ni se integró ninguna rama.
