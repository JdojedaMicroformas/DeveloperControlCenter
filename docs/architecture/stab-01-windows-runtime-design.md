# STAB-01 — Arranque, persistencia y configuración inicial en Windows

**Estado:** diseño para revisión; todavía no aprobado para implementación.  
**Fecha de auditoría:** 2026-11-19.  
**Rama de trabajo:** `feature/STAB-01-windows-startup`, creada desde el merge de INC-07 en `develop` (`9226fde`).

## 1. Resultado de la verificación Git

- `develop` contiene el merge de INC-07: `9226fde merge: complete INC-07 alerts and dashboard`.
- Árbol limpio al iniciar esta actividad.
- `main` permaneció en `b14f3a92b6045910f97b573fe1188ce23437e019`; `develop` en `9226fde54de070cd9bbd0463461f58215442d3a0`.
- `git remote -v` no devolvió remotos.
- Se creó `feature/STAB-01-windows-startup` desde `develop`. No se modificaron `main` ni `develop`.

## 2. Auditoría de la implementación actual

### A. Arranque y publicación

**API.** `dotnet run --project src/DeveloperControlCenter.Api --launch-profile http` inicia Kestrel. El perfil `http` fija `ASPNETCORE_ENVIRONMENT=Development` y `http://localhost:5191`. El perfil `https` fija `https://localhost:7250` y también `http://localhost:5191`. `Program.cs` no fija directamente `UseUrls`, `ListenLocalhost` ni una dirección; fuera de `dotnet run`, `launchSettings.json` no participa. `AllowedHosts` contiene localhost y 127.0.0.1, pero eso no es una instrucción de bind.

**Frontend de desarrollo.** `npm run dev -- --host 127.0.0.1` ejecuta Vite, cuyo puerto por defecto es 5173 y puede cambiar si está ocupado porque `strictPort` no está configurado. Vite reenvía `/api` a `http://localhost:5191`. La UI y la API son dos procesos independientes; Node/npm y el servidor Vite forman parte del flujo actual de desarrollo.

**Dependencia de Vite.** No hay dependencia de Vite en runtime del backend, pero actualmente es la única forma documentada de servir la UI. Vite genera `src/frontend/dist`; ASP.NET Core no registra `UseDefaultFiles`, `UseStaticFiles`, `MapFallbackToFile` ni una ubicación de frontend en publish. El API no puede servir hoy el frontend compilado sin cambios.

**Variables/configuración.** `WebApplication.CreateBuilder(args)` carga configuración ASP.NET Core: appsettings, archivo por ambiente, variables de entorno y argumentos. El perfil de desarrollo del launch settings aplica Development solo al usar ese perfil. `appsettings.json` establece `Database:Profile=Personal`; `appsettings.Development.json` lo reemplaza por `Development` y configura `developer-control-center.db`. La ruta personal se cambia mediante `Database:PersonalPath` absoluto. `ASPNETCORE_URLS` no está definido en los perfiles versionados. `OpenAPI` se registra en Development/Testing y no se mapea en Production.

**Cierre y concurrencia.** No hay launcher, mutex, lock de instancia, proceso hijo gestionado ni flujo de apagado en la UI. En desarrollo se detienen API y Vite por separado con Ctrl+C. El proceso API responde a las señales de apagado normales de ASP.NET Core, pero no hay una acción integrada para cerrar coordinadamente ambos procesos. Dos procesos pueden apuntar al mismo archivo SQLite; no se encontró protección de instancia única a nivel de aplicación.

**Estado actual de herramientas observado.** Windows x64, .NET SDK 10.0.402, runtimes .NET/ASP.NET Core 10.0.13 y 10.0.15, Node 24.22.1 y npm 11.7.0. `dotnet --info` imprimió SDK y runtimes, pero terminó con error al consultar Service Control Manager (acceso denegado); no se intentó elevar permisos. `dotnet publish -r win-x64 --self-contained true` no se ejecutó en esta fase.

### B. Persistencia

| Perfil | Selección y ruta resuelta | Comportamiento actual |
| --- | --- | --- |
| Personal / Production | Por defecto `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; en este usuario equivale a `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`. Un override solo puede ser absoluto. | Es el perfil de `appsettings.json` y `appsettings.Production.json`. |
| Development / Development | `Database:DevelopmentPath` relativo a `IHostEnvironment.ContentRootPath`; el perfil de `dotnet run --project` apunta al content root del proyecto API, por lo que la ruta documentada es `src\DeveloperControlCenter.Api\developer-control-center.db`. | La ruta depende del content root, no del directorio de trabajo arbitrario. |
| Testing / Testing | Archivo absoluto dentro de un hijo directo único de `%TEMP%` con sufijo GUID, por ejemplo `%TEMP%\dcc-test-<guid>\test.db`. | Las factorías crean la carpeta antes del host; validan perfil, ruta canónica y reparse points. |

El resolver canoniza rutas, valida la correspondencia perfil/ambiente, prohíbe aliases entre bases y revisa enlaces/junctions. No acepta connection strings libres para elegir el archivo. El factory de diseño usa SQLite `:memory:`. La ruta personal indicada es la ruta configurada por código; durante esta auditoría no se abrió, consultó ni migró ningún archivo personal o de desarrollo.

**Hallazgo de primer arranque:** `SqliteDatabasePathResolver` no crea el directorio padre de Personal. Si `%LOCALAPPDATA%\DeveloperControlCenter` aún no existe, al abrir SQLite puede fallar antes de levantar el API. El directorio Testing sí lo crean las factorías; el de Development ya forma parte del árbol del proyecto. STAB-02 debe crear solo el directorio de datos previsto y comprobar ACL/ruta antes de abrir la base.

`DatabaseMigrationHostedService.StartAsync` llama `Database.MigrateAsync` para el perfil resuelto en cada host. Esto incluye Personal al iniciar Production. No toma un respaldo automáticamente, no confirma al usuario ni migra una copia temporal antes de cambiar el archivo operativo. La migración precede a los otros hosted services por orden de registro; una excepción detiene el arranque. El mecanismo de respaldo disponible es `SqliteDatabaseBackup.CreateConsistentBackupAsync`: SQLite online backup, destino nuevo exclusivo, `integrity_check` y `foreign_key_check`. No tiene agenda ni política de retención/restauración automática. El restore documentado requiere detener la aplicación y producir un archivo destino nuevo.

No se encontró configuración explícita de `PRAGMA journal_mode=WAL`. El proveedor puede abrir archivos existentes que usen WAL; el helper online backup cubre transacciones confirmadas en WAL. No se debe copiar solamente `.db` mientras la app esté activa ni manipular `.db-wal`/`.db-shm` a mano. La app no tiene un proceso de respaldo automático.

**Actualizaciones actuales:** no existe pipeline de publish, número de versión del producto, instalador ni actualizador. Al arrancar una versión actual se aplican migraciones directamente sobre la ruta seleccionada. No se verificó comportamiento contra una copia de una base personal, deliberadamente.

### C. Credenciales

Jira usa `WindowsCredentialStore`; GitHub usa `WindowsGitHubPrivateKeyStore`. Ambos llaman `CredWriteW`, `CredReadW` y `CredDelete` de Windows Credential Manager. El valor del secreto no se guarda en SQLite. La protección en reposo la provee Credential Manager/Windows; el código no implementa su propio cifrado DPAPI. Las entradas están asociadas a IDs locales y configuradas con persistencia local de Windows. Los bytes temporales de escritura/lectura se limpian en memoria.

- Tras reiniciar DCC, `ReadAsync` vuelve a llamar Credential Manager para el mismo ID; la permanencia debe probarse en STAB-02 bajo el mismo perfil Windows.
- Una entrada ausente produce `null`. Jira informa que la credencial no está configurada y marca estado de credenciales inválidas al probar/sincronizar. GitHub informa que no encontró la clave en Credential Manager.
- Las credenciales rechazadas por el proveedor se muestran como estado/mensaje público; GitHub no devuelve la clave a la UI. La pantalla Jira limpia el token guardado y no lo devuelve.
- Los schedulers evitan registrar bodies y detalles de errores Jira; el scheduler de alertas registra solo el tipo de excepción. El logger de API actual escribe a consola y no tiene archivo rotatorio ni política central de redacción. Esta auditoría no consultó el almacén real ni tokens y no puede certificar una credencial existente.
- Jira guarda primero los metadatos SQLite y luego escribe la credencial; si Credential Manager falla, podría quedar una conexión sin credencial. GitHub escribe primero la clave y tiene compensación si falla la persistencia de metadatos.

La configuración no secreta incluye ambiente, perfil de DB, URLs locales y logging. App ID/Installation ID, email, Jira Cloud ID y metadatos de conexiones son configuración/datos ordinarios; tokens Jira y claves privadas GitHub permanecen en Credential Manager. Los tokens de instalación GitHub son de memoria.

### D. Publicación y control del runtime

- El API es SDK `Microsoft.NET.Sdk.Web` en `net10.0`, sin `RuntimeIdentifier` ni propiedades de publish. El SDK instalado permite diseñar publicación self-contained `win-x64`; esa publicación no ha sido construida ni probada en esta fase. No asumir que la app actual es autocontenida: `dotnet run` usa el SDK y el runtime instalado.
- React puede compilarse con Vite en archivos estáticos. No está integrado al output/publish de API, así que el paquete actual no es una UI distribuible.
- Un launcher resulta conveniente, aunque no es una condición técnica para que Kestrel sirva contenido estático. Resuelve control de instancia, espera por health, apertura del navegador, status y cierre; además evita que el usuario coordine terminales.
- Hoy no se abre el navegador automáticamente (`launchBrowser:false`). No existe detección de otra instancia; un puerto ocupado falla o toma otro puerto según cómo se inicie.
- `AllowedHosts` no sustituye un bind explícito. Para el paquete se debe configurar Kestrel exclusivamente a `http://127.0.0.1:<puerto>` y comprobar desde otra interfaz de red que no acepte conexiones. HTTPS loopback/certificados de desarrollo no se necesitan para este runtime personal; los secretos no se envían a proveedores externos por un endpoint público.
- No hay servicio Windows, Docker, IIS, SQL Server ni actualizaciones automáticas.

### E. Configuración inicial existente

No existe wizard de inicio global. La navegación ya ofrece:

- **Projects & repositories:** crear proyectos, elegir roots inventariados, escanear y asociar repositorios.
- **Jira tasks:** crear conexión, guardar token local, probar `/myself`, sincronizar y revisar estado/errores.
- **GitHub:** guardar instalación/App ID/clave, probar acceso, sincronizar, mostrar repositorios y hora/estado de sincronización.
- **Dashboard/Alerts:** cobertura/frescura de cachés y errores locales.

Estas pantallas cubren las funciones pedidas sin duplicarlas. La pantalla Overview todavía usa tarjetas de resumen estáticas y un CTA a inventario; no es un checklist de configuración pendiente. Jira puede sincronizar según `NextSyncAtUtc` mediante scheduler; GitHub se sincroniza desde su pantalla. La propuesta reutiliza estas páginas y solo añade una entrada contextual al launcher/overview si hace falta.

## 3. Riesgos a resolver en la implementación

1. **Migración personal en startup:** hoy puede alterar una base persistente sin backup previo. Es el riesgo principal.
2. **Directorio LocalAppData ausente:** el perfil Personal no asegura que exista el directorio.
3. **Instancias concurrentes:** no hay lock por base/ruta; pueden duplicar schedulers y competir por SQLite.
4. **Binding:** URLs explícitas solo están en launch settings y no garantizan loopback al publicar.
5. **UI:** Vite es requisito operativo documentado; una publicación API sola no incluye la UI.
6. **Rutas relativas de Development:** el archivo vive bajo content root y el comportamiento cambia según empaquetado/working directory. Debe permanecer aislado de la ruta Personal.
7. **Logs:** solo consola; no existe captura/rotación supervisada del proceso invisible de una app de escritorio. La redacción no está centralizada para todas las categorías.
8. **Recuperación:** existe backup consistente, pero no backup antes de migrar ni guía/flujo de rollback desde el runtime.
9. **Actualización/downgrade:** no hay detección de esquema más nuevo que la versión binaria, rollback de archivos ni versionado de paquete.
10. **Credential Manager real:** el comportamiento está respaldado por el adaptador, pero no se consultaron credenciales reales ni se realizó prueba de reinicio en este audit.

## 4. Diseño propuesto

### 4.1 Decisión de distribución

Empaquetar una carpeta Windows x64 self-contained desde un proyecto launcher local, sin installer en la primera etapa. El paquete contiene launcher, runtime .NET, API, recursos nativos de SQLite y `wwwroot` con React compilado. Se construye manualmente y se distribuye localmente; no comprueba ni descarga actualizaciones de Internet. El paquete no requiere Node/Vite para iniciar.

Mantener datos fuera de la carpeta del paquete, que puede reemplazarse en una actualización:

```text
%LOCALAPPDATA%\Programs\DeveloperControlCenter\<version>\
  DeveloperControlCenter.Launcher.exe
  DeveloperControlCenter.Api.dll
  runtime/ y dependencias autocontenidas
  wwwroot/                 # React/Vite dist

%LOCALAPPDATA%\DeveloperControlCenter\
  personal.db              # conserva la ruta actual
  Backups\                 # snapshot online por migración/backup manual
  Logs\                    # log local rotatorio
  settings.json            # solo opciones no secretas, si se requieren
  locks\                   # archivos de exclusión por ruta de base
```

No mover ni renombrar automáticamente el `personal.db` ya existente. El primer paquete debe reconocer esa ruta actual. Configuración de repositorios inventariados continúa apuntando a ubicaciones que eligió el usuario; el paquete no copia ni modifica esos repositorios.

### 4.2 Arquitectura de ejecución

```mermaid
flowchart TD
  User[Usuario Windows] -->|abre| Launcher[DCC Launcher · WinExe]
  Launcher -->|lock exclusivo para DB| Lock[%LOCALAPPDATA%\\DCC\\locks]
  Launcher -->|perfil Production + config local| Host[ASP.NET Core Host]
  Host -->|bind solo 127.0.0.1| Kestrel[Kestrel]
  Kestrel -->|/ y assets estáticos| React[React compilado · wwwroot]
  Kestrel -->|/api y /health| API[API + módulos DCC]
  API --> SQLite[(SQLite Personal)]
  API --> Creds[Windows Credential Manager]
  Launcher -->|abre navegador tras health OK| Browser[Navegador predeterminado]
  API -->|backup online antes de migración| Backup[Backups verificados]
  API --> Logs[Logs locales redactados]
```

Carpetas y proyectos propuestos para STAB-02 (solo cuando el diseño se apruebe):

```text
src/
  DeveloperControlCenter.Api/       # composición API y hosting reutilizable
  DeveloperControlCenter.Launcher/  # WinExe, instancia, status y cierre
  frontend/                         # fuentes React/Vite; solo build, no runtime
scripts/
  publish-windows.ps1               # build React + publish win-x64 + empaquetado
docs/architecture/
  stab-01-windows-runtime-design.md
```

### 4.3 Launcher, inicio y cierre

Propuesta concreta: un pequeño launcher WinExe en la bandeja de Windows (opciones **Abrir DCC** y **Salir**), sin servicio Windows. Reutiliza el host ASP.NET Core dentro del proceso del launcher para que `StopAsync` y la liberación de SQLite sean coordinados; extrae el bootstrap API a una factoría reutilizable y conserva el `Program` actual para `dotnet run` y TestHost.

Antes del host, canonicaliza la ruta DB y abre un archivo de lock específico a esa ruta bajo `%LOCALAPPDATA%\DeveloperControlCenter\locks` con `FileShare.None`. El handle se conserva hasta que se detenga el host; Windows lo libera si el proceso termina inesperadamente. Si no se obtiene el lock, el launcher no toca/migra la base: verifica `/health` en la instancia ya activa y abre esa instancia, o muestra conflicto si no responde.

El host usa el perfil `Personal`, `ASPNETCORE_ENVIRONMENT=Production`, la ruta de datos absoluta y bind explícito `127.0.0.1:5191` (decisión propuesta: conservar el puerto conocido). El launcher espera `/health`; solo si devuelve saludable abre `http://127.0.0.1:5191/`. El menú **Salir** cierra el host de forma ordenada, espera el cierre de hosted services y contextos y libera lock/puerto. No ofrece un endpoint HTTP de shutdown ni acepta una URL arbitraria para abrir.

La compilación self-contained `win-x64` requiere pruebas en carpeta sin runtime compartido. La versión inicial puede ser una carpeta versionada que se copia/renombra manualmente; no es un servicio Windows ni un instalador. El usuario inicia y detiene el programa mediante el launcher.

### 4.4 React servido por la API

En modo empaquetado, el launcher arranca Kestrel con estáticos de `wwwroot`: `/` sirve `index.html`, assets con cache/hash, `/api/*` y `/health` conservan sus rutas y un fallback SPA resuelve rutas cliente restantes. OpenAPI continúa desactivado en Production. El frontend ya usa rutas `/api`, por lo que comparte origen y no requiere CORS ni proxy Vite en runtime.

Un script de empaquetado ejecuta `npm ci` + `npm run build` durante la creación de versión y copia `dist` a la carpeta que publicará el launcher. No se instala ni necesita Node en el equipo usuario. En desarrollo se conservan Vite y su proxy existentes.

### 4.5 Datos, migración y actualización

Mantener `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` como ruta estable para no desconectar datos existentes. Crear el directorio faltante con permisos solo para el usuario actual antes de abrir SQLite. Nunca elegir Development por inferencia en el paquete: Production + Personal quedan explícitos.

Cambiar la política de migración de startup antes de implementar el launcher:

1. Adquirir lock de la ruta de base.
2. Si el archivo no existe, crear un DB nuevo, ejecutar todas las migraciones, comprobar integridad y arrancar.
3. Si existe y ya está actualizado, arrancar sin backup/migración innecesarios.
4. Si tiene migraciones pendientes, crear en la misma carpeta un backup online exclusivo con nombre versionado, ejecutar `integrity_check`/`foreign_key_check` y conservarlo.
5. Migrar la base activa con transacciones cuando EF/provider lo permita. Si backup, validación o migración falla, no aceptar tráfico; conservar todos los archivos y mostrar ruta/acción de recuperación sin truncar/recrear la base.
6. Para operaciones que no puedan revertirse transaccionalmente, preferir migrar una copia de trabajo verificada, cerrar conexiones, validar la copia y promoverla con reemplazo atómico en el mismo volumen, preservando el original/backup. La estrategia exacta debe probarse con SQLite Windows antes de habilitarla.
7. No restaurar ni sobrescribir automáticamente. La recuperación explícita se hace con host detenido desde un destino nuevo; conservar base anterior y backup hasta comprobar health, integridad y datos.

No copiar solo `.db` mientras está activa. Usar siempre SQLite online backup para incluir WAL; el destino debe ser nuevo, validado y en disco local. No borrar bases o backups automáticamente en STAB-02. Documentar tamaño y dejar cualquier limpieza de retención como decisión explícita.

En actualización manual, instalar el bundle nuevo en una carpeta versionada y conservar el anterior. Antes de abrir datos existentes, comparar migración actual/esperada y seguir el flujo de backup+migración. Si DB está en una versión más nueva que el bundle, abortar y explicar la incompatibilidad; no intentar downgrade ni recrear. Sin updates automáticos.

### 4.6 Logs y configuración inicial

Mantener archivos de configuración de usuario fuera del repositorio y no secretos en SQLite. Credenciales siguen en Credential Manager; el launcher no las lee ni las incluye en argumentos/env logs. Los mensajes de log nunca deben recibir tokens, clave PEM, cuerpos de requests/responses, contenido SQL ni valores de checkpoint. Registrar categorías, ID local, hora, duración y clase/status del error; limpiar datos personales y URL con query.

Añadir logs locales rotatorios en `%LOCALAPPDATA%\DeveloperControlCenter\Logs` con ACL de usuario; el tray presenta estado de arranque/DB/backup sin revelar valores sensibles. Las rutas de base y configuración se muestran solo como rutas locales. El puerto/protocolo se fija; no crea regla de firewall ni listener de red.

No duplicar los formularios existentes. Al primer inicio, Overview puede mostrar una lista pequeña y derivada del estado real: inventario sin proyecto/root, Jira opcional sin configurar o no probado, GitHub opcional sin App probada, DB/migración/backup. Cada acción navega a **Projects & repositories**, **Jira tasks** o **GitHub** existentes. Conectores no configurados son opcionales y no bloquean el dashboard. La conexión/sincronización se activa desde las pantallas actuales, respetando el comportamiento local existente.

## 5. Decisiones pendientes para aprobar STAB-02

1. Confirmar launcher de bandeja WinExe con abrir/salir y host embebido (recomendado) frente a una pequeña ventana de estado.
2. Confirmar puerto fijo `127.0.0.1:5191` o elegir otro puerto local.
3. Aprobar snapshot obligatorio antes de toda migración persistente y no ejecutar retención automática en la primera versión.
4. Confirmar que la carpeta de datos conserva exactamente `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`.
5. Decidir si se permite abrir DCC offline cuando Jira/GitHub ya están configurados; propuesta: sí, con caché y errores/frescura visibles.
6. Aprobar el checklist Overview usando páginas existentes, sin un wizard duplicado.

## 6. Plan de implementación por etapas

1. **Bootstrap de host y configuración:** factoría de host reutilizable; perfiles explícitos; create-directory seguro; bind loopback obligatorio y lock por DB antes de iniciar servicios.
2. **Estática de frontend:** build reproducible de Vite incluido en publish; servir index/assets y fallback SPA; OpenAPI solo Development; validar navegación sin Node instalado.
3. **Migraciones protegidas:** comparar migraciones, backup online único, checks integridad/FK, migración escalonada/promoción recuperable, mensajes sin datos sensibles y no-start ante falla.
4. **Launcher:** tray, mutex/lock informativo, health polling, abrir browser a URL fija, detección de instancia existente y cierre ordenado del host.
5. **Datos/logs/estado:** log rotatorio local; pantalla de inicio derivada y enlaces a las páginas existentes; conservar credenciales sin mostrarlas.
6. **Bundle Windows:** `dotnet publish -c Release -r win-x64 --self-contained true`, overlay React, carpeta versionada, manifiesto de versión/checksum interno y guía de upgrade/restore manual. Sin instalador ni update automático en esta etapa.
7. **Ensayo y certificación:** repetir base vacía, fixture aislada con datos de increments previos, upgrade, interrupción/migración fallida, restauración, segunda instancia, binding, cierre, offline y credenciales sintéticas bajo usuario Windows de prueba.

## 7. Estrategia de pruebas y aceptación

- **Arranque:** primer inicio crea directorio y DB nuevos; Profile personal fijo; health solo saludable tras completar inicio; Kestrel responde en loopback y no en IP LAN.
- **Instancias:** segundo launcher no inicia migraciones ni scheduler; abre la instancia activa; conflicto cuando el lock existe pero health no responde; caída del proceso libera lock.
- **UI publicada:** abrir `/` y cada sección funciona desde `wwwroot` sin Vite ni Node; `/api` y `/health` comparten el origen; fallback no captura `/api`; OpenAPI no publicado/visible en Production.
- **Migraciones:** con copia aislada de una versión anterior, crear backup verificado y migrar; registros se conservan; forzar fallo no altera la base origen; no sobrescribir destino existente; esquema más nuevo bloquea downgrade.
- **WAL/respaldo:** en base temporal con journal WAL y cambios confirmados, online backup pasa `integrity_check` y `foreign_key_check`; restore usa archivo nuevo después de detener host; base anterior permanece intacta.
- **Credenciales:** token/PEM sintéticos sobreviven reinicio del proceso bajo mismo usuario; credencial ausente/inválida muestra estado útil; revisar SQLite, argumentos, logs y respuestas para ausencia del sentinel. No volcar valor durante pruebas.
- **Logs:** rotación/tamaño; sin secretos, bodies, SQL ni stack traces que contengan contenido no confiable; errores de rutas aportan categoría y ayuda de recuperación.
- **Desarrollo:** launch profiles siguen funcionando con Vite/proxy; `TestingSqliteDatabase` mantiene bases temporales aisladas y no adquiere lock compartido entre rutas distintas.
- **Publicación limpia:** ejecutar bundle en VM/perfil de prueba sin .NET ni Node instalados; self-contained win-x64; start, navegación, restart, backup, migración fixture y shutdown desde el launcher.
- **Inventario/integraciones:** test de arranque no recorre roots ni ejecuta comandos de repositorios; conectores permanecen local/offline hasta acción programada/solicitada según regla aprobada.

**Criterio de cierre de STAB-02:** el flujo inicial permite abrir UI desde el launcher, ver estado local, operar el inventario, configurar opcionalmente Jira/GitHub, cerrar y reiniciar sin perder datos; la migración/backup se puede recuperar; solo escucha en localhost; suite .NET/React y pruebas Windows publicadas pasan. STAB-02 no implica nuevas conexiones, servicios Windows, instalador ni actualizador en línea.

