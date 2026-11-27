# REL-02A.14B.5 — Certificación funcional del paquete portable 0.1.4

**Dictamen:** PARCIAL — certificación funcional pendiente de sesión Windows normal.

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
| PORT-02 — persistencia tras reinicio | NO EJECUTADO | No se pudo crear el proyecto sintético por la falta de acceso HTTP entre procesos. No hay ID ni conteo sintético que reportar. |
| PORT-03 — migración 0.1.2 a 0.1.4 | NO EJECUTADO | El ZIP 0.1.2 se extrajo, pero no se inició el ciclo semilla/upgrade porque el canal HTTP necesario no estuvo disponible. No se atribuye éxito de migración al conteo del fixture fresco de PORT-01. |
| PORT-03B — reproducción de sidecars | NO EJECUTADO | No se fabricaron ni alteraron sidecars. El fixture de incidente se conserva intacto. |
| PORT-04 — compatibilidad y rollback | NO EJECUTADO | No se produjo una copia migrada a 19 ni se intentó abrirla con 0.1.2. |
| PORT-05 — seguridad y ciclo de vida | PARCIAL | El diagnóstico interno reportó binding `127.0.0.1:5191` y lock mantenido durante readiness. No se verificaron Host/Origin, segunda instancia, apagado normal ni liberación de lock mediante interacción de bandeja en esta sesión. |
| PORT-06 — revisión visual | NO CERTIFICADO | Computer Use se interrumpió con Escape. No se afirma observación visual ni certificación de bandeja/navegador. |

## Bloqueo de loopback

Las solicitudes de `curl.exe --noproxy "*"` al launcher desde otro proceso devolvieron curl (7). Para separar una restricción del entorno de un fallo de DCC, se inició un servidor de control `TcpListener` en loopback desde PowerShell y se intentó acceder desde un proceso independiente `curl.exe`; tampoco recibió conexión. El resultado comparativo indica que esta sesión de ejecución no permite certificar loopback entre procesos. No demuestra un defecto funcional del launcher ni sustituye una prueba HTTP aprobada.

La ejecución en modo diagnóstico adicional registró readiness del host y la dirección loopback, pero no generó `shutdown-complete`; por tanto, no se usa como evidencia de cierre normal. No se intentó matar el proceso ni reparar archivos. No se modificó código, paquete, ZIP, base original del incidente ni configuración global.

## Evidencia SQLite independiente

La consulta se realizó con `Microsoft.Data.Sqlite` cargado desde el runtime extraído 0.1.4, en modo `ReadOnly`. El nombre `Projects` se confirmó en el esquema antes de contar filas. Resultados de la base temporal del modo diagnóstico:

```text
PRAGMA integrity_check       => ok
PRAGMA foreign_key_check     => 0 filas
COUNT(__EFMigrationsHistory)=> 19
COUNT(Projects)              => 0
```

No se verificaron aquí proyectos de usuario, caché de GitHub, despliegues ni scripts. No se hicieron llamadas a Jira o GitHub ni se cargaron credenciales.

## Repetición desde PowerShell normal

El script `.artifacts/rel-02a-14b-5/Run-PortableCertification.ps1` se preparó para Windows PowerShell 5.1: vuelve a comprobar hashes, crea directorios únicos bajo `%TEMP%`, valida rutas temporales y puerto, extrae los ZIP originales, inicia los EXE con configuración limitada al proceso, espera HTTP, crea un proyecto sintético, solicita cierre manual por bandeja, reinicia para verificar identidad/persistencia, valida SQLite con Microsoft.Data.Sqlite y crea backup consistente por Online Backup API. Especifica la carpeta `.artifacts/rel-02a-14b-5/evidence-<GUID>` para sus evidencias y preserva las pruebas ante error. Su sintaxis se validó con el parser de PowerShell disponible; no se ejecutó aquí, pues el loopback entre procesos está restringido.

Ejecutar desde una sesión PowerShell normal de Windows, con el escritorio desbloqueado y puerto 5191 libre:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "C:\Desarrollo\DeveloperControlCenter\.artifacts\rel-02a-14b-5\Run-PortableCertification.ps1"
```

`ExecutionPolicy` se aplica solo a ese proceso. No cambies la política global. El script pide cerrar cada launcher desde **Exit** en la bandeja; no uses `Stop-Process`. Al terminar, comparte el `summary.json` y el `launcher-startup.jsonl` redactado de la carpeta de evidencia. PORT-03B, PORT-04, PORT-05 y la revisión visual seguirán pendientes hasta registrar evidencia específica; el script base no los declara aprobados.

## Riesgos y cierre

- La certificación portable no queda aprobada: no hubo respuesta HTTP externa verificable ni inspección visual.
- No se puede concluir que el launcher tenga un defecto; el servidor de control también falló por loopback bajo este entorno.
- La migración de 14 a 19, promoción SQLite, rollback, sidecars, segunda instancia, cierre normal y revisión visual siguen pendientes.
- Los hashes de ZIP se mantienen; no se generó paquete nuevo.
- No se repitieron las 196 pruebas ni el benchmark.

**REL-02A.14B.5: PARCIAL.** No es apto todavía para actualizar la instalación Personal a 0.1.4. Se requiere completar escenarios en PowerShell normal de Windows y aportar sus evidencias antes de reclasificar.
