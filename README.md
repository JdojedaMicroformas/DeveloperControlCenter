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
