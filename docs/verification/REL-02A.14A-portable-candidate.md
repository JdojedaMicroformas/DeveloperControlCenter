# REL-02A.14A — candidato portable 0.1.3

**Dictamen: APTO PARA CERTIFICACIÓN CON RESTRICCIONES.** El ZIP 0.1.3 fue generado desde una copia limpia en PowerShell normal de Windows y pasó la inspección estática, hash, metadatos y extracción. No se ejecutó el launcher: la certificación de ejecución corresponde a REL-02A.14B.

## Línea base y procedencia

- Rama: `feature/REL-02-integrations-certification`.
- Commit fuente de preparación: `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`.
- Commit documental base: `589ebea6bea49fd26be64768c01416cb9b0155e2`.
- Commit funcional evaluado por REL-02A.13.2C: `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`.
- HEAD documental al consolidar la evidencia: `4a8afa72bae057fec34788f019b365014f5b48f7`.
- `main`: `b14f3a92b6045910f97b573fe1188ce23437e019` (sin cambios).
- `develop`: `d4cd0e80c8c277504b87d3ccb4aa562cc6918a79` (sin cambios).
- Árbol limpio después del commit documental/facilitador `f180adf`.

`f180adf` contiene ajustes del empaquetador, documentación de actualización y metadata de versión del frontend. No introduce cambios funcionales de la aplicación. El empaquetador asigna `Version=0.1.3` durante `dotnet publish`; los artefactos de 0.1.2 no se sobrescribieron.

## Compatibilidad revisada

- React package metadata: `0.1.3`; el lockfile solo cambió sus dos campos de versión raíz, sin alterar dependencias.
- SQLite: 0.1.2 tiene 14 migraciones y la fuente 0.1.3 tiene 19. Se documenta backup consistente, validación y el hecho de que una base migrada no puede abrirse con 0.1.2; rollback requiere 0.1.2 y un backup previo compatible.
- Production continúa seleccionando perfil Personal sin ruta de máquina fijada.
- El launcher mantiene el binding de `127.0.0.1:5191`; el host y middleware mantienen su política local.
- Los hooks de fallos de SQLite se registran únicamente en Testing y validan el perfil aislado Testing.
- El almacén de clave GitHub conserva el prefijo `DeveloperControlCenter:GitHubApp:`.
- La selección persistente de monitoreo de repositorios continúa usando `IsMonitored`; nuevos repositorios no se presumen monitoreados.
- Las pruebas acumuladas, migraciones y evidencia certificada se reutilizan conforme al alcance, sin volver a ejecutar las 189 pruebas ni el benchmark.

## Construcción limpia

Se generó el paquete en PowerShell normal de Windows desde `git archive` del commit `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`. La extracción de fuente no dependió de archivos sin seguimiento, `node_modules` ni `.artifacts` preexistentes. La fuente manual y un `git archive` independiente del mismo commit son byte por byte iguales: SHA-256 `878F76A1525B432E56A42E36DEFD3CDDE17A7B61828360D4AD433886533BF12C`. El archivo lock luego de npm ci coincide con el lock original de ese archivo: SHA-256 `23E9A73F784FC790C5ADFA13816CFBC28E96CB807034FDF66596C1871BA9BCBB`.

Los primeros intentos desde el sandbox fallaron con `EPERM` creando `node_modules` y luego con `npm error Exit handler never called!`; allí la caché npm estaba vacía y DNS fue denegado. No se usaron esos intentos para construir. En una sesión normal de Windows, el usuario reportó `npm ping` PONG en 397 ms y `npm ci` exitoso. La misma sesión completó React build, restore .NET y publish Release self-contained `win-x64` sin `-SkipNpmCi`. El log local `publish-0.1.3.log` termina con “EMPAQUETADO FINALIZADO” y confirma ruta, SHA y commit fuente.

Versiones del entorno indicadas por el usuario: Node.js `v24.22.1`, npm `11.7.0`, .NET SDK `10.0.402`. React lint se ejecutó sobre la copia limpia: 17 archivos, 116 reglas, 0 warnings y 0 errores; también se repitió aquí sobre esa copia y terminó con exit code 0. `package-lock.json` no cambió por npm ci. No se repitió la suite de 189 pruebas ni el benchmark; se reutiliza REL-02A.13.2C.

El empaquetador/versionado se registró en `f180adf`; la evidencia posterior se consolida desde HEAD `4a8afa7`. El empaquetador creó el manifest original antes de npm audit posterior; ese manifest se conserva intacto.

## Artefactos y verificación independiente

- ZIP: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.3.zip`.
- Manifest: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.3.manifest.json`.
- Sidecar: `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.3.zip.sha256`.
- SHA-256 ZIP, manifest y sidecar: `756CF6FA33999EB96747004057FF189E2B7967A142D4F28FCF23D8F501B1C5CC`.
- Tamaño: `66,068,037` bytes; entradas ZIP: `436`.
- Manifest: versión `0.1.3`, source commit `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`, rama `feature/REL-02-integrations-certification`, SDK `10.0.402`, `win-x64`, self-contained y Release.
- El ZIP se abrió y extrajo en un directorio temporal nuevo. La extracción tuvo éxito; además, se leyeron todos los entries para comprobar integridad de descompresión y se cotejaron la cantidad de entries, tamaño y hash con el manifest.
- Ejecutable: FileVersion `0.1.3.0`, ProductVersion `0.1.3`. Incluye `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` y `Microsoft.AspNetCore.App`.
- Se encontraron `wwwroot/index.html`, un JS y un CSS versionados, Production settings, README, guía portable y notas 0.1.3. No se distribuye `appsettings.Development.json`.
- Inspección independiente: 0 entradas prohibidas (SQLite/sidecars/backups, logs, TRX, PDB, claves, secretos, `.env`, checkpoints, `node_modules`, tests o harness); 0 coincidencias en escaneo de patrones de secretos sobre contenido textual/configuración.
- Configuración Production usa perfil Personal sin ruta local embebida. No se ejecutó la aplicación; los hooks SQLite de pruebas se registran como no-op salvo entorno Testing y el paquete no contiene harness ni ensamblados de test.
- SHA-256 de 0.1.2 verificado sin cambios: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.

No se modificaron el ZIP, manifest ni sidecar durante esta inspección. El campo `npmAudit=blocked` del manifest original se mantiene deliberadamente; la auditoría posterior se registra abajo, sin reescribir silenciosamente los metadatos del paquete.

## Auditoría, riesgos y límites

- NuGet: `passed`, reutilizado de REL-02A.13.2C porque el grafo .NET no cambió.
- npm audit posterior: aprobado con exit code 0 en la copia limpia del build. JSON `auditReportVersion=2`; info 0, low 0, moderate 0, high 0, critical 0, total 0; 97 dependencias contabilizadas (4 prod, 94 dev, 73 optional según metadata, categorías que pueden solaparse). JSON local: `C:\Users\jdojeda\AppData\Local\Temp\DCC-Release-0.1.3-f5bdfe05a4d449a59b39091d7b0cc271\npm-audit-0.1.3.json`, SHA-256 `DE63E146BCF1A53DD0D6146D6A6DA6E88A6A290A0963DB47A9022A15E9445520`. Vinculación de evidencia: ZIP SHA-256 `756CF6FA…01B1C5CC`, source commit `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`. El JSON se leyó y sus conteos se validaron; el manifest previo conserva su valor original `npmAudit=blocked`.
- React Doctor: no ejecutado; el ping de conectividad desde esta sesión terminó `ENOTFOUND registry.npmjs.org`. Se mantiene pendiente, no se reporta como limpio.
- Benchmark: permanecen las medianas 20.4%–56.8% por encima de la referencia histórica, sin causa demostrada.
- Certificación real GitHub y validación visual del launcher empaquetado: siguen pendientes. La ejecución del ZIP corresponde a REL-02A.14B y no se intentó.
- No se accedió a SQLite Personal, Credential Manager, credenciales reales, ni GitHub remoto.

El empaquetado y la inspección estática quedaron aprobados, con restricciones explícitas: incremento de medianas del benchmark entre 20.4% y 56.8% sin causa demostrada; certificación GitHub real pendiente; ejecución visual/funcional del ZIP pendiente para 14B; y actualización de SQLite Personal pendiente. Este dictamen solo habilita revisión/certificación, no distribución general ni actualización de la instalación personal. No se accedió a SQLite Personal, Credential Manager ni GitHub real. No se publicó ni modificó `main`/`develop`.

## Próximo paso

Continuar con REL-02A.14B por separado, usando el ZIP y hash exactos anteriores. No regenerar el paquete para ejecutar las pruebas de runtime. La actualización de SQLite Personal requiere autorización/ventana y backup validado posterior.
