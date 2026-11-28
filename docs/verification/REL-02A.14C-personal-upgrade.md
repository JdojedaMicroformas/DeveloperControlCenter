# REL-02A.14C — Actualización controlada de Personal a 0.1.4

**Dictamen: ACTUALIZACIÓN COMPLETADA**
**Fecha local:** 2026-11-27
**Rama:** `feature/REL-02-integrations-certification`
**HEAD de origen:** `dbc7c99b008d09d18345705eb5d718228c53d458`

## Alcance y protección

Se actualizó la instalación Personal de DCC 0.1.2 a 0.1.4 según la autorización del usuario. Se utilizó exclusivamente la base Personal existente en `C:\Users\jdojeda\AppData\Local\DeveloperControlCenter\personal.db`. No se creó un proyecto sintético, no se ejecutó Test Access ni sincronización Jira/GitHub, y no se leyeron valores de Credential Manager. No se modificaron permisos ni datos remotos.

La instalación 0.1.2 se conservó intacta en `C:\Users\jdojeda\Downloads\DeveloperControlCenter-win-x64-0.1.2\DeveloperControlCenter`. La nueva publicación se extrajo en `C:\Users\jdojeda\Downloads\DeveloperControlCenter-win-x64-0.1.4\DeveloperControlCenter`. Versiones de archivo verificadas: 0.1.2.0 y 0.1.4.0. El ZIP 0.1.4 conservó SHA-256 `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`.

Antes de iniciar se confirmó que DCC y el puerto 5191 estaban libres y que no había variables persistentes de perfil/ruta sobrescribiendo la configuración. La instancia 0.1.4 recibió `Database__Profile=Personal`, `Database__PersonalPath` con la ruta indicada y `ASPNETCORE_ENVIRONMENT=Production` solo en su proceso. El directorio de datos mantuvo la ubicación previamente certificada.

## Respaldos

Antes de arrancar se creó un respaldo SQLite consistente mediante SQLite Online Backup API:

`C:\Users\jdojeda\AppData\Local\DeveloperControlCenter\backups\personal-before-REL-02A14C-20261128-013959-5774b87ff19c4db0b16cb1beac78e180.db`

- Tamaño: 3,330,048 bytes.
- SHA-256: `A02D542670C2133575414FD9DD02C9CF7825EF0295106A4D8BA0F51EE4123751`.
- `integrity_check`: `ok`; `foreign_key_check`: 0 filas.
- Esquema previo: 14 migraciones y 58 tablas.
- Huella lógica de tablas, conteos y claves primarias igual a la fuente: `B09F51F9B50C84CE26CB9ED76529715C963F0A6A5133E143D776CD3E7CBBA56D`.

El migrador creó además su respaldo interno pre-migración junto a la base: `C:\Users\jdojeda\AppData\Local\DeveloperControlCenter\personal.db.backup-20261128T0144306574155Z-43613921331342ea97f2feed1df11377.db`. Se conservó. La inspección de solo lectura produjo el mismo SHA-256 que el respaldo externo y confirmó `integrity_check=ok`, cero errores FK, las mismas 14 migraciones y la misma huella lógica. No se eliminaron ni manipularon WAL/SHM manualmente.

## Inicio, datos y recuperación

La instancia 0.1.4 inició dos veces con la misma ruta Personal y publicó el listener exclusivamente en `127.0.0.1:5191`. En ambas aperturas `/health` respondió HTTP 200; `/` y el asset JavaScript de React respondieron HTTP 200. La lista local de instalaciones GitHub mostró dos entradas en estado cacheado `Connected`, con conteos de 1 y 276 repositorios; sus datos persistidos suman 277 repositorios y 5,413 elementos. En la segunda entrada continuaban registrados 8 repositorios stale. No se interpretó el estado cacheado como prueba de autenticación vigente.

El estado de SQLite previo a la migración tenía 14 migraciones, 58 tablas, 2 instalaciones GitHub, 277 repositorios, 5,413 elementos, 0 proyectos y 0 instancias Jira. Después de la migración y del segundo reinicio:

- `integrity_check=ok`; `foreign_key_check` sin errores.
- 19 migraciones y 61 tablas; se añadieron cinco migraciones y tres tablas de sincronización.
- 2 instalaciones, 277 repositorios y 5,413 elementos; 0 proyectos y 0 instancias Jira.
- Los conteos y fingerprints de claves primarias de las tablas de inventario, caché GitHub y Jira permanecieron iguales desde la primera validación posterior a la migración hasta la reapertura final.
- `IsMonitored` quedó en falso para los 277 repositorios existentes; no se seleccionó ningún repositorio para monitoreo durante la actualización.
- Sin trabajos GitHub activos ni ejecuciones en curso; no hubo sincronización remota.

Durante las dos sesiones la evaluación local de alertas agregó filas a `AlertEvaluationRuns` (190 antes; 193 después de la primera apertura; 194 después de la segunda). La primera sesión también agregó una alerta y su evento local. No hubo cambios posteriores en esas tablas salvo la ejecución local adicional. Este historial de evaluación es separado de la caché GitHub; no se atribuyen esos eventos a actividad remota.

La instalación anterior conserva el mismo esquema de clave de Credential Manager: `DeveloperControlCenter:GitHubApp:{installation-guid}`. Los identificadores locales de instalación persistieron (comparados por fingerprints). No se consultaron blobs ni se afirmó que la credencial pudiera autenticarse. La certificación de conexión real sigue pendiente.

## Cierre y liberación

El usuario confirmó manualmente **Exit** desde la bandeja en ambas sesiones 0.1.4. Después de cada cierre se confirmó que el proceso launcher y el listener 5191 habían desaparecido. El registro final indicó `shutdown-complete`, `sqliteLockHeld=false`; el helper pudo adquirir el lock y abrir SQLite en modo solo lectura. Tras el segundo cierre, WAL y SHM estaban ausentes, y la base conservó integridad y claves foráneas correctas.

## Reversión y estado operativo

La versión 0.1.2 permanece intacta, pero la base Personal ahora está en esquema 19. 0.1.2 no debe arrancarse contra esa base, ya que el binario anterior no conoce las cinco migraciones nuevas. Ante un problema, cerrar 0.1.4 normalmente y conservar la base actual, ambos respaldos y los archivos auxiliares. Restaurar un respaldo solo con DCC cerrado, a una ruta nueva y después de validar integridad/FK; no sobrescribir automáticamente la base migrada. Para volver a 0.1.2 se requeriría una copia compatible restaurada en ruta separada y una autorización/procedimiento de recuperación independiente.

## Limitaciones

- Esta actualización no certifica autenticación ni sincronización real de Jira o GitHub; no se ejecutaron operaciones remotas.
- La presencia de las dos instalaciones y su caché no demuestra que Credential Manager pueda recuperar una clave en este momento.
- No se generó ni publicó una liberación nueva; se instaló el ZIP candidato ya certificado.
- No se repitieron suites de pruebas, benchmark ni auditorías de dependencias: no eran parte de la validación operativa Personal.
- No se consultó ni alteró la base fuera de la ruta Personal autorizada, salvo sus respaldos indicados.

## Evidencia reproducible

La evidencia redactada de esta sesión está bajo `.artifacts/rel-02a-14c/` (ignorada por Git): `baseline.json`, `backup-validation.json`, `internal-backup.json`, `post-upgrade.json`, `reopen-api-validation.json` y `final-post-reopen.json`. El helper usa SQLite en modo `ReadOnly`, activa `query_only`, adquiere el lock normal de DCC y registra conteos/fingerprints sin exportar contenido de filas.

No se conserva ninguna credencial ni nombre de repositorio en este informe. La matriz de certificación se actualizó en `docs/release/REL-02-test-matrix.md`; el checkpoint de sesión permanece local en `.checkpoints/REL-02A.14C-personal-upgrade.md`.
