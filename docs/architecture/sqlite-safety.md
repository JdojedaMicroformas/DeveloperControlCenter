# Rutas, migraciones y respaldo SQLite

## Perfiles

| Perfil | Ambiente requerido | Ruta base | Uso |
|---|---|---|---|
| `Development` | `Development` | `developer-control-center.db` relativo al content root de API | Trabajo local de desarrollo |
| `Personal` | `Production` | `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` | Datos personales persistentes |
| `Testing` | `Testing` | Archivo absoluto dentro de un directorio GUID nuevo, hijo directo de `%TEMP%` | Tests, TestHost y certificaciones |

Testing exige configurar `Database:Profile`, `Database:TestingRoot` y `Database:TestingPath`. La aplicación comprueba que la carpeta exista, tenga sufijo GUID, que el archivo quede dentro de ella, que no se aliasen las rutas Personal/Development y que ningún elemento de ruta existente sea symlink/junction. El host de pruebas debe generar la carpeta y la ruta antes de iniciarse. Si falta una condición, no se crea contexto ni se ejecuta migración.

No se admite una cadena `ConnectionStrings:ControlCenter` para elegir la base. La migración se ejecuta como servicio de inicio, una vez finalizada la configuración del host y antes de aceptar solicitudes. La base de Testing no conserva pooling SQLite entre hosts. La factoría de diseño de EF apunta a `:memory:` y no debe utilizarse para aplicar cambios a una base operativa.

## Respaldo y restauración

No uses `Copy-Item` sobre el archivo `.db` de una aplicación activa. SQLite puede mantener transacciones confirmadas en `-wal`, y el archivo `-shm` coordina lectores.

El adaptador `SqliteDatabaseBackup.CreateConsistentBackupAsync(source, destination)` abre origen en solo lectura, crea un destino nuevo de forma exclusiva y ejecuta la API online backup de SQLite. Al terminar consulta `PRAGMA integrity_check` y `PRAGMA foreign_key_check`; si falla, elimina solo el destino que creó. Puede usarse para crear una copia de respaldo y para restaurar hacia otro archivo nuevo (backup como origen y destino nuevo como resultado). Detén la aplicación antes de cambiar la configuración para usar la restauración validada; conserva la base anterior hasta verificar el arranque y la consulta de datos.

La certificación no modifica la base personal. Para migración incremental, la prueba crea una base temporal con un esquema anterior, guarda datos, hace backup online hacia otra base temporal, migra solo la copia y valida los datos y la integridad.
