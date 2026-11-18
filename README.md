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

La base por defecto es `developer-control-center.db` en el directorio desde el que se inicia la API y está excluida de Git. La cadena puede sobrescribirse con `ConnectionStrings__ControlCenter`. No guardes secretos en configuración versionada.

## Migraciones

```powershell
dotnet ef migrations add NombreDescriptivo --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --output-dir Persistence/Migrations
```

INC-00 instala la migración inicial automáticamente al iniciar la API. La base local no es un artefacto versionado.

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
