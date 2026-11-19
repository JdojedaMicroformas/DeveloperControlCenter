# INC-06.1 — Certificación funcional del catálogo SQL

**Resultado: PARCIAL.** El flujo integral se certificó por HTTP contra un host ASP.NET Core real y SQLite aislada. La comprobación de junctions pasó; Windows no permitió crear un symlink con esta cuenta, por lo que ese caso queda pendiente. Se registró además un incidente de migración accidental de la SQLite principal, revertido y verificado; véase la sección de integridad.

## Alcance y aislamiento

- Rama observada: `feature/INC-06-sql-scripts`, HEAD de INC-06 `e6de406`. No se modificaron las referencias Git `main` ni `develop`; no hubo merge.
- La API se ejecutó en Release, ambiente Development, solo en `http://127.0.0.1:5299`.
- Se creó una copia transaccional con `sqlite3.Connection.backup()` desde `src/DeveloperControlCenter.Api/developer-control-center.db`, antes de aplicar INC-06. La copia inicial reportó `quick_check=ok` y 8 migraciones. El inventario original tenía 1 instalación GitHub; las tablas de proyectos, repositorios, sesiones, Jira y releases no tenían filas.
- Dentro de la carpeta temporal ignorada bajo `src/DeveloperControlCenter.Api/bin/Release/net10.0/inc06.1-certification`, se creó un repositorio Git sintético, sin remoto ni commit, con archivos de prueba. El inventario lo descubrió como repositorio normal, sin remoto y limpio/sin commit según el resultado de sus metadatos. No se leyó ni modificó otro repositorio.
- El host aplicó las migraciones a la copia: 8 → 12. Tras detener y reiniciar usando la misma cadena SQLite, el host informó que la base estaba actualizada; los datos persistieron.
- No se usaron credenciales externas, GitHub API, Jira, SQL Server ni servidores remotos. El código de API configura SQLite (`UseSqlite`); el flujo solo leyó archivos para obtener su huella.

## Solicitudes y resultados HTTP

Los IDs siguientes son sintéticos, generados durante la prueba. Se omiten respuestas con datos de otras integraciones.

| Operación | Resultado |
| --- | --- |
| `GET /health` | `200`, `{"status":"Healthy"}` |
| `GET /openapi/v1.json` | `200` |
| Crear proyecto, configurar root y `POST /api/scan-roots/{id}/scans` | `201`, `201`, `202`; escaneo completado |
| `POST /api/sql-scripts` para A, B, C | `201` cada uno |
| Registrar inclusión exacta A/B/C en release | `201` cada una |
| `POST .../dependencies` para A → B | `201` |
| Intento de ciclo y orden incompatible | `400` cada uno |
| Intento de incluir en release cerrada | `409` |
| Agregar evidencia de texto después del cierre | `201` |
| Escanear archivo A modificado y asociar esa nueva revisión en release siguiente | `200` y `201`; estado de la revisión nueva `Pending`, sin estado heredado |

Ejemplo representativo de alta, con valores sintéticos:

```http
POST /api/sql-scripts
Content-Type: application/json

{"projectId":"2a703e28-1418-4f5c-ab4d-0fd939da57a9","projectComponentId":null,"repositoryId":"98339906-7f66-4aba-85f8-1fde872260e9","relativePath":"A.sql","scriptKey":"inc06.cert.a","name":"Synthetic A","idempotencyKey":"cert-create-a"}
```

La respuesta `201` incluyó `currentSha256` y `currentRevisionId`; no devolvió el contenido del archivo. Se repitió con mismo payload/clave y se recibió el mismo ID. El mismo `IdempotencyKey` con otro nombre produjo `409`.

## Hashes y revisiones

SHA-256 se comparó en la máquina local con el valor devuelto por la API para los bytes exactos:

| Fixture | SHA-256 |
| --- | --- |
| `SELECT 9;` con LF final | `BEDACE1935BA86BD8C909E7450F195D9E9678C5700C46BDB44D69D7B53090AE5` |
| Los mismos caracteres con CRLF final | `172C9C87E60A256604CE9FA146A101AB95DB0D7ED214D1823AC930D81BFB0A59` |
| A, revisión 1 | `674626530F5EC08DFB3A0A5007F98AD61F89C5F39604DEF6D729DEC19A121369` |
| A, revisión 2 | `9ADB759198BECA00D7230849810B15A1D82D4BC7DBFF86DA7D6E447D3DABE0EE` |

Los valores LF/CRLF son distintos. UTF-8 BOM y UTF-16 LE se registraron con hash coincidente con SHA-256 calculado localmente sobre el archivo y `EncodingName` correcto. La revisión 2 de A quedó en una release posterior; la API devolvió `latestState=null` y `isPending=true` en QA aunque A/revisión 1 tenía éxito declarado.

## Estado por ambiente y flujo integral

En la release sintética QA registró A `Succeeded`, B `Failed` y C `Skipped` con justificación. C sin justificación dio `400`. La dependencia de B quedó satisfecha por el éxito exacto declarado de A; B siguió pendiente por su fallo. C también siguió pendiente. UAT no tenía declaraciones: los tres scripts quedaron pendientes, sin estado observado. La comparación QA/UAT se hizo contrastando las dos respuestas de `/api/sql-scripts/environment-status`; el producto no dedujo que UAT tuviera versiones instaladas.

Claves de idempotencia de intentos y eventos: mismo contenido retornó `201` con ID previo; contenido distinto con la misma clave dio `409`. Al cerrar la release, cambiar composición dio `409`; agregar evidencia histórica siguió permitido (`201`).

Después de detener y reiniciar el host con la copia, `GET /api/sql-script-executions?projectId=...` recuperó tres intentos. El endpoint de estado volvió a entregar `Succeeded, Failed, Skipped` para QA y tres filas pendientes para UAT. La evidencia posterior al cierre y la nueva revisión pendiente también se recuperaron.

## Seguridad y append-only

| Caso | Resultado |
| --- | --- |
| `../outside.sql` | `400` |
| Archivo inexistente | `422`, estado Missing conservado en catálogo cuando ya había revisión |
| Archivo de 10 MiB + 1 byte | `422` |
| Repositorio inventariado fuera de todos los scan roots accesibles | `422` |
| Dependencia cíclica | `400` |
| Dependencia que contradice el orden | `400` |
| `Skipped` sin justificación | `400` |
| Reutilización de clave idempotente con contenido diferente | `409` |
| Junction apuntando fuera de la carpeta del repositorio | `422`; la API no siguió el enlace |
| Symlink | **No ejecutable en este host:** `mklink` devolvió “Carece de privilegios suficientes”. No se cambió Developer Mode ni configuración global. La suite automatizada también marca este fixture como omitible cuando Windows deniega el privilegio. |

Con el host detenido, se intentó actualizar una revisión, borrar un evento y borrar evidencia directamente en la copia SQLite. Las tres operaciones fueron rechazadas por triggers append-only. `integrity_check=ok`, cero violaciones FK; los conteos quedaron en 8 revisiones, 8 eventos y 1 evidencia.

El schema de revisión contiene metadatos/hash/ruta; se verificó que no incluye columnas de cuerpo (`Body`, `Content`, `SqlText`). Los logs del host reiniciado no contienen los marcadores de SQL sintético ni patrones de credencial revisados. No se envió SQL en las solicitudes; el escáner solo leyó bytes para hash. No se ejecutó SQL ni se abrió conexión SQL Server.

## Migraciones y conservación de datos

La copia de certificación migró de las 8 migraciones previas a las 12 actuales. Después de la migración: `integrity_check=ok`, `foreign_key_check=0`, 1 instalación GitHub preservada, y los endpoints HTTP de GitHub (`1`), Jira (`0`), Work Sessions (`0`), Projects y Repositories respondieron correctamente tras reiniciar. La copia de certificación tiene un proyecto y dos repositorios sintéticos (el segundo se usó para comprobar un root no autorizado).

### Incidente de aislamiento y restauración

Durante dos intentos iniciales de reiniciar el host, la configuración de conexión no se propagó como se esperaba. El arranque desde el directorio API usó temporalmente `src/DeveloperControlCenter.Api/developer-control-center.db` y aplicó las cuatro migraciones INC-06. El proceso fue detenido; no se enviaron escrituras de escenario a esa base. Se creó un backup local antes de restaurar. El primer rollback apuntó a `20261119004415_DeploymentControl`, lo cual también revirtió `20261119005250_ReleaseLifecycleEvents`; esa migración fue reaplicada inmediatamente.

Estado final comprobado de la base principal: 8 migraciones (hasta `20261119005250_ReleaseLifecycleEvents`), `integrity_check=ok`, cero violaciones FK. Los conteos de filas de las 37 tablas comunes entre el backup previo a restauración y la base restaurada coinciden; GitHub sigue con una instalación. El hash binario de SQLite cambió por las operaciones de migración/rollback, así que la base no puede describirse como inalterada a nivel de archivo. Los backups/copias y fixtures permanecen bajo la carpeta ignorada `bin/Release/.../inc06.1-certification`; no se añadieron a Git.

La certificación queda parcial porque el caso de symlink no se pudo materializar con los privilegios disponibles y porque ocurrió ese incidente operativo, aunque el esquema y los conteos se restauraron y verificaron.

## Validaciones automatizadas

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: correcto, cero warnings/errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-restore --no-build -m:1`: 28 unitarias y 49 de integración aprobadas (77 total, 0 fallidas, 0 omitidas). El primer intento simultáneo con build no conectó al testhost; la repetición secuencial con loopback autorizado terminó correctamente.
- `npm run build`: correcto.
- `npm run lint`: correcto.
- React Doctor `--verbose --scope changed`: 91/100; dos warnings de complejidad de `DeploymentsPage` y `SqlScriptsPage`, sin errores de seguridad.
- `dotnet ef migrations has-pending-model-changes`: no hay cambios de modelo pendientes. La herramienta EF 10.0.9 es anterior al runtime 10.0.13.
- `git diff --check`: correcto.

Las cuatro migraciones quedan en la copia aislada y no se aplican a la base principal. La API de certificación se detuvo al completar las consultas de recuperación.
