# Developer Control Center

Aplicación Windows local para administrar proyectos y flujos de desarrollo. Consulta [la arquitectura](docs/architecture/overview.md), [ADR 0001](docs/decisions/0001-foundation.md) y [AGENTS.md](AGENTS.md).

## Requisitos

- .NET SDK 10
- Node.js y npm

## Ejecutar en desarrollo

1. En una terminal, desde la raíz:

   ```powershell
   dotnet run --project src/DeveloperControlCenter.Api --launch-profile http
   ```

   La API queda en `http://localhost:5191`, el health check en `/health` y el documento OpenAPI en `/openapi/v1.json`. En el primer arranque, EF Core aplica las migraciones a SQLite.

2. En otra terminal:

   ```powershell
   cd src/frontend
   npm install
   npm run dev -- --host 127.0.0.1
   ```

   Abre la URL local que muestra Vite.

## Compilar y validar

```powershell
dotnet restore DeveloperControlCenter.sln
dotnet build DeveloperControlCenter.sln
dotnet test DeveloperControlCenter.sln
cd src/frontend
npm ci
npm run build
npm run lint
```

## Bases SQLite y respaldos

La API selecciona la base con un perfil explícito (`Database:Profile`); ya no usa cadenas SQLite libres ni el directorio de trabajo para decidir la base:

- **Desarrollo:** `appsettings.Development.json` selecciona `DevelopmentPath=developer-control-center.db`, anclado al directorio del proyecto API (`src/DeveloperControlCenter.Api`). EF Core aplica migraciones solo a esa base al iniciar con el perfil Development.
- **Personal:** el perfil Production selecciona `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`. La ruta se puede cambiar únicamente con `Database:PersonalPath` absoluto en configuración local no versionada.
- **Pruebas:** requieren simultáneamente ambiente `Testing`, `Database:Profile=Testing`, una ruta absoluta y una carpeta exclusiva con sufijo GUID bajo `%TEMP%`. El host rechaza rutas relativas, bases de desarrollo/personales, symlinks y junctions antes de abrir SQLite o migrar.

La suite crea una carpeta temporal nueva por host y desactiva el pooling de conexiones. El proceso de pruebas no recibe una cadena de conexión genérica. La factoría de diseño de EF usa SQLite en memoria, por lo que los comandos de diseño no seleccionan una base persistente por accidente. Nunca configures `Testing` para apuntar a una base personal o de desarrollo.

El host toma un lock exclusivo de la ruta durante toda su vida. Al detectar migraciones pendientes en una base existente, crea y valida un backup online, migra una copia de trabajo y promueve el resultado únicamente cuando se puede garantizar la operación; una base nueva se crea directamente. Las migraciones no se aplican a una base persistente antes de que Kestrel haya tomado el puerto. No ejecutes certificaciones contra una base existente: para probar migraciones incrementales, crea una copia aislada mediante el backup de SQLite y aplica las migraciones a esa copia. `SqliteDatabaseBackup.CreateConsistentBackupAsync(origen, destinoNuevo)` incluye transacciones confirmadas que estén en WAL y valida `integrity_check` y `foreign_key_check`. El destino debe ser nuevo. Para restaurar, genera primero otro archivo nuevo desde el backup, valida integridad y referencias, detén la aplicación y cambia la configuración local de ruta de forma deliberada; no sobrescribas en caliente el archivo activo ni copies solo `.db` mientras haya WAL activo.

No guardes secretos en configuración versionada.

## Migraciones

```powershell
dotnet ef migrations add NombreDescriptivo --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --output-dir Persistence/Migrations
```

La migración inicial y posteriores se aplican con la protección de backup/staging descrita arriba. La base local no es un artefacto versionado.

## Runtime Windows local

El launcher de bandeja está en `src/DeveloperControlCenter.Launcher`. Compila el frontend y publica el launcher para Windows x64:

```powershell
.\scripts\Publish-PortableWindows.ps1 -Version 0.1.0
```

El ZIP versionado se genera en `.artifacts/distribution`. Extrae `DeveloperControlCenter/DeveloperControlCenter.Launcher.exe`. La aplicación inicia la API en `http://127.0.0.1:5191`, espera a que las migraciones seguras terminen y abre esa URL fija en el navegador predeterminado. React se sirve desde `wwwroot`; en ejecución no requiere Visual Studio, .NET SDK, Vite, Node, IIS, Docker ni un servicio de Windows. El menú de bandeja permite volver a abrir DCC o salir. **Exit** detiene coordinadamente el host y libera el lock de la base.

El script usa `npm ci` para restaurar dependencias fijadas por `package-lock.json`. Si ya están instaladas y no hay conectividad, puedes omitir ese paso con `-SkipNpmCi`. La guía de compilación, primer uso y actualización manual está en [Windows portable](docs/distribution/windows-portable.md).

Solo se acepta una instancia local. Un segundo launcher abre la instancia existente únicamente después de verificar su ejecutable mediante una tubería local de usuario y un desafío; si el puerto está ocupado o la instancia no se puede comprobar, muestra conflicto y no inicia/migra otra base. El puerto queda enlazado exclusivamente a loopback. `/health` no sirve por sí solo para identificar la instancia. OpenAPI está disponible en Development/Testing, no en Production.

El publish se detiene si falta `src/DeveloperControlCenter.Api/wwwroot/index.html`; por eso el build de npm es requisito de empaquetado, no una dependencia del runtime. Para desarrollar se conservan `dotnet run` y el proxy de Vite documentados arriba.

## Inventario local (INC-01)

Desde **Projects & repositories** puedes crear proyectos, añadir varias carpetas locales autorizadas y escanearlas. Cada raíz limita la profundidad (1–20 niveles) y el número máximo de carpetas (1–50,000). Symlinks y junctions se omiten por defecto; si habilitas su seguimiento, solo se siguen destinos dentro de la raíz. Las rutas de red no se aceptan.

El escaneo solo lee metadatos locales mediante comandos Git de lectura: remoto, rama, último commit y estado. No hace fetch/pull/push, no cambia ramas ni ejecuta scripts, hooks o tareas de build. Detecta tecnologías por archivos declarativos. Los errores parciales no borran ni marcan como ausentes los registros previos; en un escaneo completo, repositorios movidos conservan su fila anterior como `Missing` y aparecen en su nueva ruta.

La API ofrece `GET/POST/PUT/DELETE /api/projects`, `GET/POST/PUT/DELETE /api/scan-roots`, `POST /api/scan-roots/{id}/scans`, `GET/DELETE /api/scans/{id}` y `GET /api/repositories` con filtros `search`, `projectId`, `technology` y `status`. Los trabajos en progreso viven en memoria y se cancelan por HTTP; los proyectos y el inventario se recuperan desde SQLite al reiniciar.

La apertura de carpetas solo acepta el ID de un repositorio catalogado bajo una raíz aún accesible; la API no acepta rutas libres para abrir.

## Memoria de trabajo Codex (INC-02)

En **Codex sessions**, inicia una sesión para un proyecto y selecciona uno o varios de sus repositorios inventariados. Guarda avances como checkpoints versionados, registra decisiones y pendientes, y usa **Copy Codex context** para copiar un resumen Markdown al portapapeles. Las sesiones pueden cerrarse, abandonarse y retomarse. Al reiniciar la API, el historial se recupera desde SQLite.

La API ofrece `GET/POST /api/work-sessions`, `GET /api/work-sessions/{id}`, transiciones `POST .../{id}/close|abandon|resume`, creación de checkpoints `POST .../{id}/checkpoints`, correcciones `POST .../{id}/checkpoints/{checkpointId}/revisions`, último checkpoint `GET .../{id}/checkpoints/latest` y contexto `GET .../{id}/context.md`. El listado acepta `projectId`, `repositoryId`, `fromUtc`, `toUtc`, `status` y `search`.

El formato de checkpoint comienza con `formatVersion: 1`, título, resumen, Markdown y arreglos `decisions`, `pendingItems` y `evidence`. Se limita Markdown a 64 KiB UTF-8; las claves de idempotencia evitan duplicados. Las correcciones agregan revisiones inmutables protegidas también por triggers SQLite. Se rechazan secretos reconocibles, HTML activo y enlaces con esquemas peligrosos; el frontend presenta el contenido como texto. La evidencia de archivo debe indicar un repositorio asociado y una ruta relativa sin segmentos `..`; la aplicación no abre ni lee la ruta. Los datos persistidos no contienen comandos ejecutables.

Para ejecutar los tests de memoria de trabajo:

```powershell
dotnet test DeveloperControlCenter.sln -m:1
```

## Jira Cloud de solo lectura (INC-03)

Abre **Jira tasks** para configurar una conexión, probarla, sincronizarla y asociar tareas con proyectos, repositorios o sesiones Codex locales. Se aceptan sitios `https://<sitio>.atlassian.net`. Los tokens personales usan Basic Auth contra el sitio; los tokens scoped usan el gateway fijo de Atlassian con Cloud ID (Basic para usuario, Bearer para service account). Usa alcances de lectura, por ejemplo `read:jira-work` y `read:jira-user` para la identidad actual; Jira debe conceder visibilidad de los proyectos correspondientes.

El token se guarda en Windows Credential Manager bajo el usuario actual. SQLite solo conserva metadatos de conexión y la caché de tareas. El token se envía únicamente al API local al guardar la conexión, no se devuelve al frontend y no debe copiarse a logs, checkpoints o capturas. Para eliminar la credencial local usa `DELETE /api/jira/connections/{id}`; también revoca el token en Atlassian si ya no debe ser válido. Esta integración no modifica tareas ni proyectos Jira.

La búsqueda usa `POST /rest/api/3/search/jql` con `nextPageToken`; la búsqueda de proyectos usa su paginación `startAt`. No se siguen redirecciones. Se limita la conexión a HTTPS de sitios `*.atlassian.net` o al gateway `api.atlassian.com`; respuestas 401/403, 429 y errores de red se presentan como credenciales inválidas, permisos, rate limit o estado offline. La caché permanece disponible cuando Jira no responde y se marca potencialmente desactualizada. La sincronización incremental aplica diez minutos de solapamiento; la reconciliación completa se puede iniciar manualmente y también se agenda semanalmente.

La prueba automatizada usa HTTP simulado y SQLite temporal. No hay credenciales Jira autorizadas en este entorno: la certificación real de lectura queda pendiente y no se considera aprobada. Antes de aceptar INC-03, configura una credencial de alcance mínimo mediante la UI, prueba `/myself`, lee una tarea permitida y documenta únicamente el resultado (sin token ni datos sensibles).

Consulta el [procedimiento de estabilización y certificación INC-03.1](docs/verification/inc-03.1-stabilization.md) para React Doctor, estado de auditoría de dependencias y pasos de comprobación real.

El estado de certificación INC-03.2, incluyendo dependencias bloqueadas por falta de credenciales y resultados de regresión, está en [certificación Jira Cloud](docs/verification/inc-03.2-jira-certification.md).

## GitHub App de solo lectura (INC-04)

Abre **GitHub** para registrar una GitHub App y consultar únicamente repositorios de la instalación seleccionada. En GitHub crea una App privada, configura permisos de repositorio en solo lectura para **Metadata**, **Contents**, **Pull requests**, **Commit statuses**, **Checks** y **Actions**, e instálala seleccionando solo los repositorios autorizados. Copia el App ID, el Installation ID y la clave privada PEM generada por GitHub en el formulario local. La clave se guarda en Windows Credential Manager del usuario actual; no se devuelve al navegador ni se persiste en SQLite. El Installation access token se conserva solo en memoria y se renueva cinco minutos antes de vencer. El JWT RS256 tiene una validez de nueve minutos y tolerancia de reloj de un minuto.

La API de GitHub usa únicamente `https://api.github.com`, HTTPS, sin seguir redirecciones. La creación del Installation access token requiere un `POST` de autenticación; las consultas de repositorios autorizados, ramas, commits, pull requests, reviews, commit statuses, check runs y workflow runs son `GET`. La aplicación no ejecuta workflows, modifica PRs ni realiza operaciones Git remotas de escritura. Revisa el mapeo endpoint/permisos y los pasos de certificación real en [integración GitHub](docs/architecture/github-integration.md) y [ADR-0005](docs/decisions/0005-github-app-read-only.md).

La sincronización incorpora los repositorios que la instalación autoriza, los identifica por ID estable de GitHub y actualiza nombre/ruta visible ante un rename. Los remotos locales múltiples se guardan en `RepositoryRemotes`; la migración convierte el campo histórico `RemoteUrl` en una fila `origin` sin reemplazar entidades ni asociaciones. Los datos cacheados permanecen consultables offline y se marcan desactualizados ante fallos, sin inferir que un permiso ausente signifique que el dato ya no exista. Las coincidencias Jira desde ramas, commits y títulos de PR quedan como sugerencias; solo pueden asociarse con tareas de instancias Jira configuradas y la confirmación o descarte es manual.

INC-04.1 verificó parcialmente una conexión real, sincronización, recuperación tras reinicio y caché offline. La certificación completa queda pendiente de comprobar un repositorio privado y estados reales de PR/reviews/CI, que no estaban presentes en el repositorio autorizado durante la ejecución. Consulta el [informe de certificación](docs/verification/inc-04-github-certification.md). El estado de Jira INC-03.2 permanece pendiente por falta de credenciales y no se considera certificado.

## Releases y despliegues locales (INC-05)

Abre **Deployments** para configurar ambientes y componentes de un proyecto, asociar repositorios, crear releases y registrar intentos por componente/ambiente. Un intento incluye por separado SHA fuente, versión, SHA-256 e identificador del artefacto. Los rollbacks son intentos nuevos con artefacto destino explícito. Puedes agregar eventos, evidencia manual y verificaciones; la aplicación no ejecuta despliegues ni verificaciones automáticas.

Una versión aparece verificada solo si el intento fue declarado exitoso, la verificación está aprobada, existe evidencia asociada y la identidad observada coincide con la identidad declarada. INC-05 rechaza el modo `AuthenticatedAutomation` porque aún no autentica identidades de CI; la evidencia de automatización revisada por una persona se etiqueta `DeclaredAutomationEvidence`. Un intento posterior sin verificación suficiente marca incertidumbre aunque quede una versión verificada histórica.

Las rutas principales usan `/api/deployments`: ambientes, componentes, releases, `attempts`, historial, matriz y comparación entre dos ambientes del mismo proyecto. Eventos, evidencias y verificaciones son append-only e idempotentes; reutilizar una clave con diferente contenido responde HTTP 409. Las releases cerradas no aceptan cambios y ambientes/componentes se desactivan sin eliminar historial. Las referencias de archivo son relativas a repositorios asociados y nunca se leen. Para el detalle de datos, estados y límites consulta [arquitectura de despliegues](docs/architecture/deployments.md) y [ADR 0006](docs/decisions/0006-local-deployment-control.md).

## Dashboard y alertas locales (INC-07)

**Dashboard** consolida señales de proyectos, Jira, GitHub, sesiones Codex, releases, despliegues y scripts SQL desde la caché local. **Alerts** muestra episodios activos y resueltos, historial, cobertura de fuentes y reglas. Abrir la pantalla consulta SQLite; la evaluación manual y programada usa la misma caché sin forzar sincronizaciones ni hacer llamadas externas.

Las reglas cubren inactividad Jira/PR, CI fallido, checkpoint desactualizado, releases/scripts pendientes según intención explícita, despliegues fallidos o sin verificar, diferencias de ambientes bajo política, y conectores offline/caché vencida. `Unknown` no limpia alertas activas. Reconocer no resuelve; suprimir requiere motivo y puede expirar. Episodios y eventos históricos se conservan. Consulta [arquitectura INC-07](docs/architecture/inc-07-alerts-dashboard.md) y [ADR 0009](docs/decisions/0009-local-alerts-dashboard.md).

## Catálogo de scripts SQL (INC-06)

En **SQL Scripts**, registra scripts que pertenezcan a repositorios ya inventariados, escanea una ruta relativa autorizada y asocia una revisión exacta a una release. La aplicación calcula SHA-256 de los bytes originales y persiste solo hash y metadatos; nunca guarda el cuerpo SQL. Los eventos por ambiente (`Planned`, `Started`, `Succeeded`, `Failed`, `Cancelled`, `Skipped` o `NotApplicable`) son declaraciones locales. `Skipped` exige justificación. Evidencias y eventos se anexan y una corrección crea un registro nuevo.

El escaneo no sigue symlinks/junctions, no acepta rutas de red o fuera del root, no ejecuta archivos y no modifica el repositorio. La aplicación no conecta a SQL Server ni ejecuta scripts. Los estados no certifican qué versión está instalada remotamente. Consulta [diseño y contratos](docs/architecture/inc-06-sql-scripts-design.md) y [ADR-0007](docs/decisions/0007-sql-script-catalog.md).
