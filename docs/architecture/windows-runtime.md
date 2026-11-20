# Runtime local de Windows

## Composición

```mermaid
flowchart LR
  User[Usuario de Windows] --> Launcher[Launcher WinForms en bandeja]
  Launcher -->|Mutex por SID| Coordination[Coordinación de instancia]
  Launcher -->|StartAsync / StopAsync| Host[ApiHost compartido]
  Host -->|127.0.0.1:5191| Browser[Navegador local]
  Host --> Static[React compilado en wwwroot]
  Host --> Routes[API y health]
  Host --> Startup[Lock SQLite y migración segura]
  Startup --> DB[(LocalAppData DeveloperControlCenter/personal.db)]
  Launcher -. segunda instancia: desafío en Named Pipe .-> Coordination
```

## Host único

`ApiHost.Build` reúne servicios, middleware, rutas y archivos estáticos. `Program.Main` lo ejecuta para `dotnet run`; `LauncherRuntime` construye el mismo host en modo launcher; `WebApplicationFactory<Program>` usa el entry point público para `TestServer`. La configuración de Testing sigue requiriendo una ruta SQLite temporal explícita.

En modo launcher, Kestrel escucha en `IPAddress.Loopback` puerto 5191. El middleware valida `Host` y, si existe, `Origin`; no se habilita CORS. `/api`, `/health` y `/openapi` no caen en el fallback de React. La SPA se sirve desde el directorio `wwwroot` junto al launcher. Los nombres de assets con hash reciben caché inmutable por un año; `index.html` lleva no-store. OpenAPI solo se mapea en Development y Testing.

El proyecto de Vite genera directamente en `src/DeveloperControlCenter.Api/wwwroot`. `dotnet publish` del API o launcher falla temprano si no existe `index.html`, y el launcher incluye ese contenido en su salida/publish. Node y Vite solo participan al compilar UI.

## Identidad, instancia y puerto

El launcher calcula nombres de mutex y named pipe locales a partir del SID Windows actual. Toma el mutex antes de construir el host; no adquiere un lock SQLite. Si otro proceso posee el mutex, el segundo launcher solicita `OPEN` por la tubería del usuario actual, comprueba PID y ruta del ejecutable servidor y valida el desafío/URL fija. Nunca acepta una dirección del cliente. Si no puede validar al dueño, informa conflicto y no inicia el host.

Si el mutex está disponible pero el puerto 5191 pertenece a otro programa, Kestrel falla al enlazar. La migración corre en `IHostedLifecycleService.StartedAsync`, después de que Kestrel empieza correctamente; así, un error de binding ocurre antes de abrir/migrar SQLite. El launcher muestra errores con categorías generales y sin cadenas de conexión ni excepciones privadas. `/health` se usa para esperar disponibilidad local después del inicio, nunca como prueba de identidad.

Al salir desde la bandeja, primero se detiene la tubería, luego se llama `StopAsync` con timeout acotado, se dispone el host y por último se libera el mutex. Los schedulers locales y Jira esperan que SQLite termine de inicializar antes de arrancar, así que una migración lenta no provoca trabajo concurrente sobre el esquema anterior. El servicio de migración libera el lock SQLite durante parada o disposición, incluidos los arranques incompletos. El host no expone una ruta HTTP de apagado.

## Datos y migraciones

Production usa `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; el API resuelve la ubicación explícitamente y crea/valida el directorio sin seguir reparse points. No cambiar la ruta en una actualización. El lock exclusivo lo posee el host durante su vida; evita que dos hosts compitan por el mismo archivo.

Para bases existentes, el host comprueba integridad y versión de esquema. Si el esquema ya coincide, no genera backup. Si requiere migración, hace backup online validado, migra staging, comprueba historial/integridad/relaciones y preservación de filas, cierra pools y promueve en Windows solo cuando no quedan sidecars WAL/SHM abiertos. Backup y staging se conservan ante error; nunca hay rollback automático. Una base con esquema más nuevo, datos inválidos o promoción incierta detiene el inicio.

Testing continúa aislado en carpetas temporales de identidad única. Ninguna prueba de runtime selecciona el perfil Personal; la prueba Production usa un override explícito a un archivo sintético temporal. No abrir la base personal durante build, tests ni certificación.

## Configuración y credenciales

`appsettings.Production.json` solo declara el perfil Personal y niveles de log. La ruta de usuario usa la convención LocalAppData; overrides deben estar fuera de Git. Jira y GitHub conservan sus adaptadores actuales de Windows Credential Manager; la composición nueva no carga ni imprime secretos. Los logs de arranque del subsistema SQLite solo registran etapa y tipo de fallo.

## Ejecución

Desarrollo continúa usando:

```powershell
dotnet run --project src/DeveloperControlCenter.Api --launch-profile http
cd src/frontend
npm run dev -- --host 127.0.0.1
```

La distribución local (sin instalador ni actualizador) se publica así después de compilar React:

```powershell
dotnet publish src/DeveloperControlCenter.Launcher -c Release -r win-x64 --self-contained true -o .artifacts/windows-x64
```

Iniciar `DeveloperControlCenter.Launcher.exe`, abrir desde el icono de bandeja o elegir **Exit** para cerrar. La app no instala servicios y no escucha en interfaces de red.

## Límites de certificación

Las pruebas automatizadas comprueban el host HTTP, contenido estático, fallback, binding loopback mediante direcciones del servidor, guardas de Host/Origin, colisión de puerto antes de migración, restart, liberación de lock, mutex y protocolo de named pipe. No demuestran por sí solas el comportamiento visual de NotifyIcon, el shell del navegador de la máquina final ni la conectividad desde otro dispositivo físico. La publicación y ejecución WinForms en una estación de usuario deben validarse aparte antes de declarar certificada esa experiencia.
