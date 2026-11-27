# REL-02A.14B.5 — Certificación funcional del paquete portable 0.1.4

**Dictamen:** PARCIAL — ejecución normal de Windows iniciada; migración a 0.1.4 y escenarios restantes pendientes.

**Rama:** `feature/REL-02-integrations-certification`

**HEAD de inicio:** `8ed85fd739f52ac8ee5d5c8d59b95c95ed9b1b1f`

**Commit fuente del paquete:** `1e8f55d41034b2b68602e92d3248530d9b45c481`

**Commit funcional certificado:** `a402defcf32f983528da029aeccdf1fd5a3aaf07`

## Preflight

- El árbol estaba limpio y la rama/HEAD coincidieron con la línea base autorizada. `main` y `develop` no se modificaron.
- El puerto 5191 estaba libre y no había instancia Personal ejecutándose al iniciar la prueba.
- SHA-256 verificados contra los valores autorizados:
  - 0.1.2: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
  - 0.1.4: `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE`.
- Ambos ZIP se extrajeron correctamente fuera de la instalación. El manifest externo de 0.1.4 declara versión, tamaño `66,073,705`, 436 archivos y el mismo hash. No existe manifest externo 0.1.2 junto al ZIP; su hash sí fue verificado.
- Para las ejecuciones se pasaron `Database__Profile=Personal`, `Database__PersonalPath` absoluto bajo un directorio temporal nuevo y `ASPNETCORE_ENVIRONMENT=Production` al proceso hijo únicamente. No se configuraron variables persistentes ni se consultó la SQLite Personal.
- Las bases temporales y sidecars que resultaron de intentos interrumpidos se conservaron en `.artifacts/rel-02a-14b-4/runtime-cert-65af93bd684944de8c56a46b5fd823fd/`; no se limpiaron ni reutilizaron.

## Resultados por escenario

| Escenario | Estado | Evidencia y límites |
|---|---|---|
| PORT-01 — instalación limpia 0.1.4 | PARCIAL | Ejecutable extraído del ZIP oficial iniciado con una ruta SQLite temporal. Microsoft.Data.Sqlite confirmó en `data-smoke-diagnostic/personal.db`: `integrity_check=ok`, `foreign_key_check=0`, 19 filas en `__EFMigrationsHistory` y 0 proyectos. El log de diagnóstico del launcher registró `hostStarted=true`, `hostReady=true`, `listenerAddresses=http://127.0.0.1:5191` y lock SQLite adquirido. No se consiguió HTTP 200 externo desde esta sesión ni se verificaron React/assets por HTTP. |
| PORT-02 — persistencia tras reinicio | NO EJECUTADO | El seed 0.1.2 creó un proyecto sintético, pero aún no se reinició con 0.1.2 ni se validó su recuperación tras reiniciar. |
| PORT-03 — migración 0.1.2 a 0.1.4 | PARCIAL | En PowerShell normal el EXE 0.1.2 devolvió HTTP 200 en `/health`, `/`, JS y `/api/projects/`; creó un proyecto por HTTP 201 con ID `7d938545-610b-4dc1-b106-8408646709d1` y cerró mediante Exit con `shutdown-complete`, puerto y lock liberados. La lectura independiente posterior confirmó 14 migraciones, integridad `ok`, cero errores FK, un proyecto y el mismo ID. El runner se detuvo antes de crear/verificar el backup por un fallo del verificador; no se inició aún el upgrade 0.1.4. |
| PORT-03B — reproducción de sidecars | NO EJECUTADO | No se fabricaron ni alteraron sidecars. El fixture de incidente se conserva intacto. |
| PORT-04 — compatibilidad y rollback | NO EJECUTADO | No se produjo una copia migrada a 19 ni se intentó abrirla con 0.1.2. |
| PORT-05 — seguridad y ciclo de vida | PARCIAL | El diagnóstico interno reportó binding `127.0.0.1:5191` y lock mantenido durante readiness. El seed manual confirmó cierre normal y liberación de puerto/lock. Host/Origin y segunda instancia siguen sin verificar. |
| PORT-06 — revisión visual | NO CERTIFICADO | Computer Use se interrumpió con Escape. No se afirma observación visual ni certificación de bandeja/navegador. |

## Conectividad y fallo del harness

En la ejecución del agente, `curl.exe --noproxy "*"` no pudo conectar al launcher ni al `TcpListener` de control. La posterior ejecución manual desde PowerShell normal sí verificó HTTP real y loopback con el ZIP 0.1.2; el bloqueo anterior se limita a esa sesión automatizada y no se atribuye a DCC. La conectividad del ZIP 0.1.4 sigue pendiente.

El runner completó el seed 0.1.2 y su cierre normal, pero falló al cargar `Microsoft.Data.Sqlite` dentro de Windows PowerShell 5.1 (`Could not load one or more required types`). El error ocurrió en el verificador, después de cerrar DCC; no evidencia fallo del producto. La base de ese intento se preservó. Se sustituyó la carga in-process por un helper .NET 10 separado con referencias a DLL del ZIP verificado. El helper compiló y leyó la base en modo solo lectura, confirmando 14 migraciones, integridad `ok`, FK 0 y un proyecto con el ID creado por HTTP. No se llegó al backup del flujo original. Después, se creó una copia de verificación independiente por Online Backup API; pasó sus comprobaciones, pero no es todavía la copia de backup/promoción del nuevo flujo completo.

## Evidencia SQLite independiente

La consulta del fixture nuevo se realizó con `Microsoft.Data.Sqlite` del runtime extraído 0.1.4, en modo `ReadOnly`. El nombre `Projects` se confirmó en el esquema antes de contar filas. Resultados:

```text
PRAGMA integrity_check       => ok
PRAGMA foreign_key_check     => 0 filas
COUNT(__EFMigrationsHistory)=> 19 (fixture nuevo del intento diagnóstico)
COUNT(Projects)              => 0 (fixture nuevo del intento diagnóstico)
```

La base seed 0.1.2 se comprobó en modo solo lectura con el helper separado: `integrity_check=ok`, FK 0, 14 migraciones, tabla `Projects` presente, un registro, ID `7D938545-610B-4DC1-B106-8408646709D1`. No se verificaron caché GitHub, despliegues ni scripts. No se hicieron llamadas a Jira/GitHub ni se cargaron credenciales.

La copia de verificación separada por Online Backup API conserva una fila de proyecto y 14 migraciones; su SHA-256 es `3E3B0B2949E8F814C7F1624196825FF086874FDD9181E0120167C17D09FB96C9`. Se creó bajo `.artifacts/rel-02a-14b-5/helper-validation/`; la base fuente no se abrió para escritura.

## Repetición desde PowerShell normal

El script `.artifacts/rel-02a-14b-5/Run-PortableCertification.ps1` vuelve a comprobar hashes, crea directorios únicos bajo `%TEMP%`, valida rutas y puerto, extrae los ZIP originales, inicia EXE con configuración limitada al proceso, espera HTTP, crea proyectos sintéticos, solicita cierres normales por bandeja, reinicia para comprobar persistencia, valida SQLite y crea backup Online. La lectura/backup utiliza ahora un helper .NET 10 aislado que referencia DLL del ZIP, en lugar de cargar tipos .NET en Windows PowerShell 5.1. El helper ya compiló y leyó la base seed anterior sin modificarla. Las evidencias nuevas quedan bajo `.artifacts/rel-02a-14b-5/evidence-<GUID>`.

Ejecutar desde una sesión PowerShell normal de Windows, con el escritorio desbloqueado y puerto 5191 libre:

```powershell
$seedDb = Join-Path $env:TEMP 'DCC-REL-02A-14B-d8175c1dd8594b0f8b2cdb118220ebde\sqlite-upgrade\personal.db'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "C:\Desarrollo\DeveloperControlCenter\.artifacts\rel-02a-14b-5\Run-PortableCertification.ps1" -ExistingSeedDatabasePath $seedDb
```

`ExecutionPolicy` se aplica solo a ese proceso. No cambies la política global. Esta variante solo abre la base fuente en lectura y la clona a una carpeta GUID nueva por Online Backup API; no la sobrescribe ni elimina. El script pide cerrar cada launcher desde **Exit** en la bandeja; no uses `Stop-Process`. Al terminar, comparte el `summary.json` y `launcher-startup.jsonl` redactado de la nueva carpeta de evidencia. PORT-03B, PORT-04, PORT-05 y la revisión visual seguirán pendientes; el script no los declara aprobados.

## Riesgos y cierre

- La certificación portable no queda aprobada: el seed 0.1.2 sí tuvo HTTP real, pero faltan upgrade, rollback, cierre/reapertura completo y revisión visual.
- El fallo confirmado fue del adaptador SQLite in-process en PowerShell 5.1; se reemplazó por un helper .NET aislado y el helper ya pasó una lectura de verificación real.
- La migración de 14 a 19, promoción SQLite, rollback, sidecars, segunda instancia, cierre normal y revisión visual siguen pendientes.
- Los hashes de ZIP se mantienen; no se generó paquete nuevo.
- No se repitieron las 196 pruebas ni el benchmark.

**REL-02A.14B.5: PARCIAL.** No es apto todavía para actualizar la instalación Personal a 0.1.4. Se requiere completar escenarios en PowerShell normal de Windows y aportar sus evidencias antes de reclasificar.
