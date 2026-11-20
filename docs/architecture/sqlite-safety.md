# Rutas, locks, migraciones y respaldo SQLite

## Perfiles y selección de ruta

| Perfil | Ambiente requerido | Ruta | Política |
|---|---|---|---|
| `Development` | `Development` | `developer-control-center.db` bajo el content root de API, salvo override existente | Configuración conservada |
| `Personal` | `Production` | `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` | Ruta existente conservada; el directorio se crea en el primer inicio |
| `Testing` | `Testing` | Archivo absoluto dentro de un directorio GUID nuevo, hijo directo de `%TEMP%` | Obligatoriamente aislado por host/prueba |

`Database:Profile` debe ser explícito; no se admite `ConnectionStrings:ControlCenter`. Testing exige `Database:TestingRoot` y `Database:TestingPath` absolutos, existentes y dentro de un root GUID. La ruta se valida antes y después de crear el directorio. No se siguen symlinks ni junctions. El directorio recibe una comprobación de escritura mediante un archivo temporal vacío, eliminado al finalizar.

Las pruebas de perfil Personal deben configurar `Database:PersonalPath` a una ruta temporal aislada. Nunca deben dejar que un host de test resuelva el valor Personal predeterminado de LocalAppData.

## Exclusión por base

Antes de abrir SQLite, el servicio de inicio prepara la carpeta y adquiere un `FileStream` exclusivo (`FileShare.None`) asociado a la ruta absoluta canónica. El nombre del archivo lock contiene un SHA-256 de la ruta normalizada y no almacena la ruta. El handle permanece durante toda la vida del host; cierre normal y terminación del proceso liberan el handle del sistema operativo. Los archivos lock vacíos se conservan para evitar carreras de creación/borrado. Una segunda instancia que use la misma ruta falla antes de migrar; rutas distintas tienen locks distintos.

El lock vive en el API, por lo que también protege el arranque directo sin launcher. No hace falta adquirir un segundo lock en un futuro launcher: este deberá iniciar el mismo host/proceso y dejar que el API sea su único propietario.

## Inicio y migraciones

1. Validar y crear el directorio, verificar reparse points y escritura.
2. Adquirir el lock exclusivo antes de abrir o migrar la base.
3. Para base ausente, migrar un archivo staging nuevo y promoverlo solo tras validar esquema, integridad y claves foráneas.
4. Para base existente, comprobar `integrity_check`, `foreign_key_check` e historial de migraciones. Rechazar una base corrupta, sin historial reconocible o con migraciones desconocidas/más nuevas.
5. Si no faltan migraciones, arrancar sin generar respaldo.
6. Si hay migraciones pendientes, hacer respaldo online exclusivo en el mismo volumen/carpeta, verificarlo y crear otra copia de trabajo mediante online backup.
7. Migrar la copia de trabajo, comprobar que todas las migraciones conocidas quedaron aplicadas, validar integridad/foreign keys y comprobar que ninguna tabla anterior perdió filas.
8. Cerrar conexiones y limpiar pools SQLite. Si quedan archivos `-wal` o `-shm`, detener promoción; nunca borrarlos manualmente.
9. En Windows, reemplazar mediante `File.Replace` en el mismo volumen. Si el método falla, la base activa no se restaura ni se sobrescribe desde código; el arranque se detiene. Fuera de Windows, la promoción de una base existente se rechaza.

Los respaldos exitosos se conservan bajo el directorio de la base con nombre único. Las copias staging fallidas también se retienen para diagnóstico. No se restaura automáticamente ni se eliminan bases/respaldos existentes. Un backup fallido puede limpiar únicamente el archivo destino parcial que esa operación acaba de crear; nunca reemplaza un destino previo.

La validación de conservación compara tablas que existen en el backup con la copia migrada, verifica que permanezcan presentes y que sus conteos no disminuyan. Esto detecta pérdidas de filas, aunque no sustituye una auditoría semántica de cada transformación futura.

## WAL y operación manual

No copiar el archivo `.db` mientras SQLite pueda tener transacciones en WAL. `SqliteDatabaseBackup.CreateConsistentBackupAsync` usa la API online backup y valida el resultado, incluyendo las transacciones confirmadas en WAL. Nunca borrar `-wal`/`-shm` manualmente. Un sidecar que permanezca al momento de promover significa que no se pudo demostrar exclusividad suficiente: cierre aplicaciones SQLite externas y vuelva a iniciar. La base original permanece como estaba; el backup válido permanece disponible.

Para restauración manual, detener el host, crear un destino nuevo mediante backup online desde el archivo elegido, validar integridad y foreign keys, y cambiar la configuración solo después de verificar el destino. Conservar la base anterior. STAB-02A no restaura automáticamente.

## Recuperación manual detallada

1. Cerrar DCC normalmente y esperar a que el proceso API termine. No restaurar mientras exista el lock. No terminar un proceso durante un inicio normal salvo que esté bloqueado y se haya aceptado la interrupción.
2. Identificar el backup con nombre `*.backup-<UTC>-<GUID>.db`. Un archivo `.staging-*` o un backup vacío dejado por una caída abrupta no se considera válido por su nombre: comprobar integridad, foreign keys, historial de migraciones y los datos esperados.
3. Validar el candidato en solo lectura. Si `sqlite3.exe` ya está disponible, ejecutar `sqlite3.exe -readonly "<backup>" "PRAGMA integrity_check;"` y `sqlite3.exe -readonly "<backup>" "PRAGMA foreign_key_check;"`; el primer resultado debe ser `ok` y el segundo no debe devolver filas. Consultar `__EFMigrationsHistory` y verificar una muestra de registros conocida. No instalar herramientas como parte de esta recuperación.
4. Elegir un nombre de destino nuevo que todavía no exista. Crear la copia mediante SQLite online backup (por ejemplo, `.backup '<destino-nuevo>'` desde `sqlite3.exe -readonly '<backup>'`); no copiar el `.db` con Explorer si puede haber WAL/SHM.
5. Repetir `integrity_check`, `foreign_key_check`, historial y verificación de datos sobre el destino. Conservar el backup fuente y la base previa.
6. Arrancar el API apuntando temporalmente a la ruta nueva usando el override `Database:PersonalPath`/`Database__PersonalPath`, con `Database:Profile=Personal` y ambiente `Production`. Mantener el API en localhost. Consultar `GET /health` y después revisar registros del proyecto. No reubicar ni reemplazar la base anterior durante la validación.
7. Solo después de validar puede elegirse la ruta recuperada como base activa. Detener DCC antes de cualquier cambio y conservar la base previa con nombre distinto. No borrar copias de recuperación hasta confirmar el siguiente respaldo.

## Inyección de fallos de certificación

El API solo registra `TestingSqliteStartupFaultInjector` cuando `IHostEnvironment` y `Database:Profile` indican Testing. Los controles `Database:TestingFailurePoint` y `Database:TestingFailureMode` no habilitan puntos de fallo en Production ni Development. Los puntos son `BeforeBackup`, `DuringBackup`, `DuringMigration`, `AfterStagingValidation`, `BeforeFileReplace` y `AfterFileReplace`. El modo `Throw` prueba excepciones controladas. El modo `Pause` escribe una señal junto a la base temporal y espera; únicamente las pruebas pueden terminar ese proceso hijo. `DuringBackup` pausa después de crear el destino vacío, antes de la llamada nativa de copia; no equivale a una caída a mitad de páginas de la copia online. No se ejecutan ni se evalúan scripts SQL almacenados en el inventario.

## Diagnóstico y secretos

El servicio registra la etapa y el tipo de excepción (`Directory`, `Lock`, `Integrity`, `Schema`, `Backup`, `Migration`, `Promotion`) sin ruta, cadena de conexión, SQL, contenido de datos ni credenciales. El host falla cerrado y propaga un mensaje de etapa redactado, sin la excepción interna sensible. Las claves y tokens siguen fuera de SQLite y logs.

## Comprobaciones

Las pruebas usan directorios GUID temporales y verifican: migración inicial, ruta creada, base actualizada sin backup, migración pendiente con conservación de filas, rechazo de esquema futuro/corrupción sin cambios, lock duplicado/liberado, aislamiento de rutas distintas y backup WAL con transacción confirmada. Ninguna prueba apunta a la base Personal predeterminada o a la base de Development.
