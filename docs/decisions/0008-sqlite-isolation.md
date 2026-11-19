# ADR-0008: Aislamiento de bases SQLite

- **Estado:** Aceptado
- **Fecha:** 2026-11-19
- **Contexto:** una certificación INC-06 aplicó migraciones a la base local principal por la combinación de cadenas relativas y un host de pruebas que no recibía su configuración a tiempo.

## Decisión

- Elegir SQLite mediante perfiles explícitos `Personal`, `Development` y `Testing`; validar que el perfil corresponde al ambiente.
- Resolver Development contra el content root de la API. Resolver Personal bajo Local AppData, salvo ruta absoluta local explícita.
- Requerir para Testing ambiente Testing, perfil Testing, ruta absoluta dentro de un directorio hijo único de `%TEMP%` con GUID, y rechazar aliases a Personal/Development, symlinks y junctions.
- Resolver la ruta al crear el contexto y ejecutar migraciones en el arranque del host. Así los hosts de prueba reciben primero su configuración y fallan antes de conectar o migrar si falta el aislamiento.
- Configurar cada factoría de pruebas con una carpeta nueva y una base explícita; prohibir cadenas de conexión libres en tests.
- Mantener el factory de diseño EF Core en SQLite en memoria.
- Crear respaldos con `SqliteConnection.BackupDatabase`, comprobar integridad y claves foráneas, y nunca recomendar copiar solo el archivo principal mientras WAL pueda estar activo.

## Consecuencias

Las rutas ambiguas o perfiles incorrectos fallan antes de ejecutar migraciones. Testing no puede seleccionar una base persistente aun cuando `ASPNETCORE_ENVIRONMENT` esté configurado por sí solo. Las migraciones incrementales se validan sobre bases temporales/copias aisladas. La protección cubre los componentes de ruta que Windows reporta como reparse points; la prueba automatizada de creación de symlink puede no ejecutarse cuando el usuario de Windows carece de privilegios o Developer Mode.

## Alternativas descartadas

- Confiar solo en `ASPNETCORE_ENVIRONMENT=Testing`: no impide que una connection string persista o apunte a otra base.
- Mantener una cadena SQLite relativa: depende del directorio actual y puede seleccionar otra base sin que el operador lo advierta.
- Copiar directamente `.db`: no garantiza incluir transacciones confirmadas que sigan en WAL.
