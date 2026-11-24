# REL-02A.3 — Candidato portable para certificación GitHub

**Dictamen final:** **APTO PARA CERTIFICACIÓN** en perfil SQLite temporal. El bloqueo inicial por el puerto 5191 se resolvió después de que el usuario cerró 0.1.1 y autorizó su uso. La suite completa, el ejecutable publicado, HTTP, persistencia y cierre del candidato 0.1.2 quedaron verificados. La instalación Personal no se actualizó.

## Procedencia

- Rama: `feature/REL-02-integrations-certification`.
- Commit fuente incluido en `build-info.json`: `8aaae56815ca5aa3ca5f55129489e3416fff2762`.
- La corrección de sincronización REL-02A del commit `bb9588c2d81b8086d4adf63a2e5fad9e246feee8` es ancestro del commit fuente.
- Artefacto: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.2.zip`.
- SHA-256: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
- El ZIP certificado 0.1.1 no se alteró; su hash sigue siendo `A04D0059AEE857F0917F67142DBFC02D80BDCE1CF5D9732C1D5C90BF5C3DEDAC`.

## Validaciones ejecutadas

| Validación | Resultado | Evidencia/límite |
|---|---|---|
| `dotnet build DeveloperControlCenter.sln -c Release` | APROBADO | Cero advertencias y cero errores. Se ejecutó antes del cambio exclusivamente al empaquetador; no cambió código .NET. |
| `npm ci` | APROBADO | Restauró 28 paquetes desde `package-lock.json`; npm reportó cero vulnerabilidades. El primer intento aislado falló con `Exit handler never called`; el reintento con acceso de red terminó bien. El lockfile no cambió. |
| `npm run build` | APROBADO | `tsc -b` y Vite Production compilaron; JS/CSS generados bajo `wwwroot/assets`. |
| `npm run lint` | APROBADO | Oxlint terminó sin errores. |
| EF Core `migrations has-pending-model-changes` | APROBADO | Sin cambios de modelo. EF Tools 10.0.9 notificó que el runtime es 10.0.13. |
| Publicación self-contained `win-x64` | APROBADO CON AVISO | El empaquetador generó el ZIP. Restore/publish emitió `NU1900`: NuGet no pudo cargar el índice de vulnerabilidades de `https://api.nuget.org/v3/index.json`; no impidió compilar ni publicar. La auditoría NuGet queda limitada por conectividad. |
| `dotnet test DeveloperControlCenter.sln -c Release` | NO EJECUTADO | La prueba `Production_launcher_host_serves_health_on_loopback` inicia un host en `127.0.0.1:5191`. El usuario aportó evidencia manual de que 0.1.1 ocupa ese puerto con PID 38212. No se detuvo la instancia ni se inició una suite que pudiera competir por el puerto. Los 153/153 de REL-02A son evidencia histórica, no una ejecución de este commit. |
| Smoke test de 0.1.2 | NO EJECUTADO | Requeriría iniciar otra instancia en el puerto ocupado. No se abrió ni reemplazó la instalación actual. |
| `git diff --check` | APROBADO | Sin errores de whitespace al validar los cambios versionados. |

## Inspección del ZIP

- La publicación contiene 434 entradas; se leyeron/descomprimieron todas sin error. Están presentes el EXE, `appsettings.json`, `appsettings.Production.json` e `wwwroot/index.html`, junto con los assets referenciados.
- No contiene SQLite, WAL/SHM, logs, PDB, PEM/PFX/P12, `.key`, `.env`, `secrets.json`, `node_modules`, `.git`, `bin`, `obj` ni `appsettings.Development.json`.
- El escaneo no encontró bloques PEM completos. El JS minificado contiene el placeholder de la UI `-----BEGIN RSA PRIVATE KEY-----`, pero no un marcador END ni material de clave.
- Los SHA-256 de `appsettings.json` y `appsettings.Production.json` coinciden entre 0.1.1 y 0.1.2. `build-info.json` confirma `win-x64`, `selfContained=true`, `Release` y `databaseIncluded=false`.
- Se confirmó que el binario Infrastructure de ambas versiones conserva el prefijo de Credential Manager `DeveloperControlCenter:GitHubApp:`. La entidad de instalación y las migraciones no cambiaron entre el commit fuente de 0.1.1 (`e5ad31e`) y 0.1.2. La misma cuenta Windows y la misma base preservan la asociación mediante el GUID local de instalación; no se debe copiar ninguna credencial.
- El empaquetador ahora elimina y rechaza `appsettings.Development.json`, ya que el launcher fija Production y ese archivo no es necesario en distribución. El ZIP 0.1.0 y el 0.1.1 no fueron reemplazados.

## Actualización manual segura 0.1.1 → 0.1.2

Esta operación queda pendiente de autorización y ventana de mantenimiento. No se realizó en REL-02A.3.

1. Antes del mantenimiento, crear un backup SQLite consistente mediante SQLite Online Backup API hacia un archivo nuevo y validar `PRAGMA integrity_check` y `PRAGMA foreign_key_check`. No copiar únicamente `personal.db` mientras DCC está abierto/WAL activo. Si se usa `sqlite3.exe`, debe estar ya disponible; no instalar herramientas para esta actualización. Si no hay un mecanismo de backup verificado disponible, no continuar.
2. Elegir **Salir** en la bandeja. Confirmar que el proceso 0.1.1 terminó, `127.0.0.1:5191` quedó libre y se liberó el lock. Conservar íntegros el ZIP/carpeta 0.1.1 y `%LOCALAPPDATA%\DeveloperControlCenter`.
3. Extraer 0.1.2 en una carpeta nueva, verificar el SHA-256 anterior y no copiar configuración, base ni secretos al paquete.
4. Iniciar 0.1.2 con la misma cuenta Windows. Usará la base Personal en LocalAppData y Credential Manager existentes; no se migra ni exporta una clave por separado. Validar `/health`, React y GitHub mediante Test access/sync solo después de la autorización correspondiente.
5. No borrar la carpeta 0.1.1 ni el backup hasta validar la operación.

## Reversión

1. Elegir **Salir** en 0.1.2 y confirmar proceso, puerto y lock liberados.
2. Volver a iniciar el ejecutable 0.1.1 desde su carpeta conservada, utilizando la misma cuenta Windows y la misma base. No restaurar el backup encima de la base activa.
3. No hay migraciones nuevas respecto al origen 0.1.1, así que no se espera incompatibilidad de esquema; el backup permanece como recuperación adicional.
4. Si se requiere restaurar datos, mantener DCC cerrado, restaurar el backup validado a una ruta SQLite nueva, volver a verificar integridad/FK y cambiar la ruta local solo de forma deliberada. Conservar el archivo actual; no hay restauración automática.

## REL-02A.3 — Reanudación y certificación final

El usuario cerró manualmente DCC 0.1.1 y autorizó temporalmente `5191`. Antes de probar, no había proceso `DeveloperControlCenter.Launcher` y el puerto estaba libre. Se revalidó el hash del ZIP; coincidió con el valor esperado. `main` y `develop` permanecieron intactas.

### Suite y regresiones GitHub

- `dotnet test DeveloperControlCenter.sln -c Release`: **153/153 aprobadas**, cero fallidas y cero omitidas (41 unitarias, 109 integración, 3 launcher).
- Se ejecutaron además las regresiones directamente: `PartialRepositoryFailurePreservesPreviousSuccessfulSyncTimestampAndCache` y `MissingCredentialOnSyncMarksInstallationInvalidAndRetainsStaleCache`: **2/2 aprobadas**.
- La suite incluyó `Production_launcher_host_serves_health_on_loopback` y terminó liberando `5191`.

### Ejecución aislada del ZIP

- Extracción: `%TEMP%\DCC-REL02A3-Portable-befea08ccbb54b24af162cbc155b22cf\package`.
- SQLite explícita: `%TEMP%\DCC-REL02A3-Portable-befea08ccbb54b24af162cbc155b22cf\data\rel-02a3-test.db`, con `Database__Profile=Personal` y `Database__PersonalPath` explícito. La ruta canónica se comprobó bajo `%TEMP%` y distinta de `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` antes de iniciar y al reiniciar.
- No se cargó configuración GitHub en la base temporal, no se consultó Credential Manager ni se hizo ninguna petición externa.
- Primera ejecución: launcher PID 67280 y listener en `127.0.0.1:5191` con el mismo PID. Desde otro proceso: `/health` HTTP 200 (`{"status":"Healthy"}`), `/` HTTP 200, asset `/assets/index-DfeRf0Xi.js` HTTP 200 y `/api/projects/` HTTP 200 con lista vacía.
- Se creó un solo proyecto sintético. ID: `e087850f-2f8e-4f17-94fe-305960b8a34d`.
- El usuario eligió **Salir**. El host liberó el puerto y el proceso terminó; luego fue posible reiniciar el mismo EXE con la misma base. El reinicio produjo un nuevo listener loopback (PID 58136).
- Segunda ejecución: `/health`, `/`, el mismo asset JS y `/api/projects/` devolvieron HTTP 200. La API recuperó el ID sintético exacto, con un solo proyecto y sin duplicados.
- El usuario volvió a elegir **Salir**. Se confirmó que el PID 58136 terminó y que el puerto 5191 quedó libre.

### Persistencia, lock e integridad después del cierre final

Consultas de solo lectura ejecutadas después del cierre, exclusivamente sobre la SQLite bajo `%TEMP%`:

| Comprobación | Resultado |
|---|---|
| `PRAGMA integrity_check` | `ok` |
| `PRAGMA foreign_key_check` | 0 filas |
| `SELECT COUNT(*) FROM __EFMigrationsHistory` | 14 |
| Tabla `Projects` | Presente |
| Filas en `Projects` | 1 |
| ID leído mediante `Microsoft.Data.Sqlite.GetGuid` | `e087850f-2f8e-4f17-94fe-305960b8a34d`, coincide |
| Lock exclusivo de esa ruta | Adquisición satisfactoria después del cierre |
| Listener/proceso después del cierre final | Ninguno |

Los sidecars `-wal` y `-shm` seguían presentes después del cierre. No se borraron; la integridad y las claves foráneas se validaron con la base cerrada y en modo ReadOnly.

### Auditoría NuGet reintentada

`dotnet list DeveloperControlCenter.sln package --vulnerable --include-transitive` completó usando `https://api.nuget.org/v3/index.json` y la fuente local configurada. No reportó paquetes vulnerables en ninguno de los ocho proyectos. El aviso `NU1900` apareció durante el restore/publish anterior cuando no se pudo obtener el índice; no apareció en este reintento de auditoría. La auditoría no modifica el ZIP ni sus dependencias.

### Dictamen

**APTO PARA CERTIFICACIÓN.** El ZIP exacto 0.1.2 pasó la suite .NET, las regresiones GitHub y las pruebas HTTP/persistencia del launcher con una SQLite temporal aislada. El ZIP 0.1.1 y la instalación Personal permanecen intactos. Este dictamen habilita la siguiente certificación controlada; no autoriza sustituir la instalación Personal ni implica que se hayan ejecutado consultas reales a GitHub desde el perfil temporal.
