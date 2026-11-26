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

## Aclaración de promoción segura (REL-02A.14B.2)

Cuando una base existente requiere migración, la presencia de nombres `-wal` o `-shm` no se usa como prueba aislada de que haya una conexión abierta. La promoción prepara por separado el staging y la base activa mediante conexiones dedicadas sin pooling: ejecuta `wal_checkpoint(TRUNCATE)`, verifica `busy`, frames del log y frames checkpointed, cambia el journal mode a `DELETE` y verifica el modo efectivo, integridad y claves foráneas. Tras disponer la conexión, inspecciona los metadatos de sidecars y prueba apertura exclusiva de los archivos existentes y de la base principal. Cualquier checkpoint incompleto, transición no efectiva o conflicto de acceso aborta conservando base original, backup y staging; no se borran sidecars manualmente.

El lock exclusivo por ruta de DCC se mantiene durante el arranque. La transición WAL→DELETE de SQLite sirve también como exclusión a nivel de base y falla ante conexiones incompatibles; la comprobación de acceso exclusivo posterior detecta handles que permanezcan abiertos. No se usa `SqliteConnection.ClearAllPools` global, porque las conexiones de migración/backup tienen pooling desactivado y no deben afectar bases independientes. Luego de `File.Replace` se vuelve a comprobar integridad, claves foráneas e historial de migraciones. Si falla esta validación posterior, se conserva el backup y no se restaura automáticamente.

Durante un arranque fallido, `HostReadiness` permanece falso. `GitHubSyncJobQueue.StopAsync` no consulta ni escribe sus tablas de durabilidad hasta que el host alcanzó readiness; así el cierre no intenta usar tablas que una migración incompleta aún no creó. La excepción primaria del inicializador se conserva como excepción interna y se registran fase, tipo, HResult y códigos SQLite sin registrar mensajes/cadenas sensibles.

### Consecuencias y límites

- Las pruebas de Windows validan sidecars residuales generados por SQLite, un writer externo, busy checkpoint, recuperación y fallos antes/después de la sustitución.
- El lock de aplicación coordina instancias DCC. Procesos SQLite externos que ignoren ese lock se rechazan si interfieren en checkpoint, cambio de journal o apertura exclusiva; queda una ventana teórica entre terminar las comprobaciones y la sustitución, mitigada por el control de archivos de Windows y el uso local exclusivo previsto.
- Sidecars residuales no se eliminan por código. Solo se promueve si el journal efectivo es `DELETE`, el checkpoint fue completo y los archivos existentes superan la comprobación de acceso exclusivo. Los backups se conservan para recuperación manual.
- Si la preparación WAL→DELETE de la base activa termina pero una operación posterior de promoción falla, el modo journal de la base activa puede permanecer en `DELETE`; no se revierte automáticamente porque el backup es recuperación manual y no se arriesgan los datos con una segunda mutación.
