# INC-06.2 — Informe de aislamiento y protección SQLite

**Resultado: PARCIALMENTE MITIGADO.** La selección accidental de la base por pruebas y certificaciones quedó protegida por perfiles explícitos, rutas absolutas/canonicalizadas, rechazo de reparse points y migración al inicio solo después de validar el contexto. Las pruebas completas no modificaron las bases persistentes observadas. La creación/verificación directa de symlinks no pudo realizarse con los privilegios actuales de Windows y sigue pendiente en una cuenta con Developer Mode o permiso de symlink.

## Cambios

- `Database:Profile` separa `Personal`, `Development` y `Testing`; el perfil debe corresponder al ambiente.
- Development apunta al archivo bajo el content root de API. Personal usa Local AppData y requiere ambiente Production. Testing requiere ambiente Testing, perfil explícito, ruta absoluta bajo una carpeta temporal directa con sufijo GUID y rutas distintas de Personal/Development.
- Se rechazan rutas de prueba relativas, directorios no exclusivos, archivos fuera de la raíz y cualquier segmento existente marcado como `ReparsePoint` (symlink o junction).
- Todas las factorías de integración usan una carpeta y archivo temporal por host. Las pruebas que crean contextos EF sin HTTP usan el mismo resolvedor. Se deshabilitó el pooling para conexiones de Testing.
- El host resuelve la ruta al crear el contexto y migra en un `IHostedService` de inicio, después de recibir la configuración completa del host. Si falta el aislamiento, falla antes de crear contexto/migrar.
- `DesignTimeDbContextFactory` usa SQLite `:memory:`.
- `SqliteDatabaseBackup` usa SQLite online backup API, crea destino nuevo sin sobrescribir, comprueba `integrity_check` y `foreign_key_check`, e incluye contenido confirmado que siga en WAL.

## Evidencia reproducible

### Suite y builds

Ejecutados en la rama `feature/INC-06-sql-scripts` el 2026-11-19:

| Validación | Resultado |
|---|---|
| `dotnet build DeveloperControlCenter.sln -c Release --no-restore` | Correcto, cero advertencias y errores |
| `dotnet test DeveloperControlCenter.sln -c Release --no-restore -m:1` | 83 aprobadas: 28 unitarias y 55 de integración; 0 fallidas |
| `npm run build` | Correcto |
| `npm run lint` | Correcto |
| `dotnet ef migrations has-pending-model-changes ...` | Sin cambios de modelo pendientes |
| `git diff --check` | Correcto |

La CLI `dotnet-ef` muestra advertencia: herramienta 10.0.9 frente al runtime EF Core 10.0.13. El chequeo de modelo terminó correctamente. No se instaló ni actualizó herramienta global.

### Controles negativos y migración

- Pruebas de resolutor: perfil ausente, perfil incompatible con ambiente, ruta relativa, ruta de Testing sin configuración, raíz temporal sin sufijo GUID, alias con la base personal/desarrollo; todas fallan cerradas.
- Prueba con `WebApplicationFactory`: ambiente Testing sin perfil/ruta de prueba no crea el archivo personal de control y falla antes de migrar.
- Migración incremental: crea una base temporal en `20261118161742_JiraIntegration`, guarda un proyecto, genera una copia online SQLite, migra la copia al esquema actual y comprueba que el proyecto persiste, hay 12 migraciones y `integrity_check` devuelve `ok`.
- Respaldo WAL: se inserta y confirma una fila mientras la conexión original mantiene WAL activo; el backup y una restauración a otro archivo nuevo conservan la fila.
- Junction: la prueba de integración `SqlScriptApiTests.RejectsWindowsJunctionWithoutFollowingItsSqlFiles` pasó. La ruta del junction no fue seguida.
- Symlink: se intentó crear uno con `Directory.CreateSymbolicLink`, pero Windows denegó la operación por privilegios/Developer Mode. No se presenta esa ruta como certificada. La validación de atributos `ReparsePoint` se ejecuta para cada componente existente de ruta, pero hace falta repetir la prueba con un symlink real.
- Las pruebas existentes de reinicio de API siguen recuperando sus datos; cada reinicio usa la misma ruta temporal explícita y nunca la base de desarrollo.

### Bases persistentes antes y después

Captura previa y posterior a la suite de archivos SQLite y journals asociados:

| Archivo observado | Tamaño | SHA-256 antes/después | Resultado |
|---|---:|---|---|
| `src/DeveloperControlCenter.Api/developer-control-center.db` | 749,568 | `9D33D8949FB28999FF7E6D58A1BED11A11691BBDE71A24A4E141C76E46FF123D` | Idéntico |
| `...developer-control-center.db-wal` | 0 | `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855` | Idéntico |
| `...developer-control-center.db-shm` | 32,768 | `FD4C9FDA9CD3F9AE7C962B0DDF37232294D55580E1AA165AA06129B8549389EB` | Idéntico |
| Base que ya existía bajo `tests/.../bin/Debug/net10.0` | 176,128 | `4D38FCC4BF2B8B471D8B132944A7393E0577C5B6F39C75F9BD17C78E69608AE4` | Idéntico |

Antes/después se mantuvieron tamaño y `LastWriteTimeUtc` de los cuatro archivos. `PRAGMA integrity_check` se ejecutó con conexión URI `mode=ro`: `ok`. `PRAGMA foreign_key_check`: cero filas. `__EFMigrationsHistory`: 8 registros antes y después, último `20261119005250_ReleaseLifecycleEvents`. Esto coincide con la base restaurada previamente; INC-06.2 no aplicó migraciones en ella.

En el entorno de ejecución observado no existía `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; las pruebas tampoco crearon esa ruta.

## Limitaciones y riesgo residual

El aislamiento automatizado frente a bases persistentes quedó mitigado y verificado con evidencia de hash, WAL/SHM e integridad. La defensa contra symlinks está implementada, pero no se demostró creando un symlink real en esta cuenta Windows. Repetir esa prueba en un entorno autorizado antes de declarar riesgo residual cero. La prueba de junction real sí pasó. La integridad no demuestra que exista un backup externo reciente de la base personal; esta entrega implementa el mecanismo y prueba backup/restauración solo con bases temporales.
