# Checkpoint INC-02: Memoria de trabajo Codex

## Objetivo

Persistir sesiones de desarrollo, repositorios participantes y checkpoints recuperables para retomar trabajo local tras reiniciar Developer Control Center.

## Estado

Implementado en `feature/INC-02-work-memory`, derivada de `develop` después de integrar INC-01. No se modificó `main` ni se configuró remote.

## Modelo y decisiones

- `WorkSession` guarda proyecto y su nombre snapshot, título, estado, fechas e idempotencia de creación.
- `WorkSessionRepository` vincula una sesión a varios repositorios del proyecto; no combina las entidades Project y Repository.
- `Checkpoint` tiene secuencia y clave de idempotencia por sesión.
- `CheckpointRevision` conserva una instantánea versionada de Markdown, resumen y metadatos estructurados. Decisiones, pendientes y evidencias apuntan a la revisión.
- La migración `WorkMemory` agrega índices únicos y triggers SQLite para impedir update/delete de revisiones y sus detalles.
- Las correcciones agregan una revisión; reintentar igual contenido no lo duplica.
- Markdown se limpia de HTML activo/esquemas peligrosos, se valida por tamaño y se muestra como texto. Se rechazan patrones comunes de secretos.
- Las referencias a archivos exigen repo asociado y ruta relativa sin traversal; no se leen archivos ni se ejecutan comandos guardados.
- No se consultan bases ni formatos privados de Codex.

## API e interfaz

- `GET/POST /api/work-sessions`; detalle, filtros por proyecto/repositorio/fecha/estado/texto y transiciones open/closed/abandoned.
- Creación de checkpoint, revisión correctiva, último checkpoint y exportación `context.md`.
- El módulo React lista y busca sesiones, crea sesión multi-repo, muestra checkpoints/decisiones/pendientes, gestiona estado y copia contexto al portapapeles.

## Verificación

- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: exitoso.
- `dotnet test DeveloperControlCenter.sln --no-build -m:1`: 20 unitarias y 24 pruebas de integración aprobadas.
- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: exitoso, 0 warnings y 0 errores.
- `npm run build` y `npm run lint`: exitosos sin diagnósticos.
- React Doctor en los cambios de frontend: 100/100, sin problemas.
- `dotnet ef migrations has-pending-model-changes`: sin cambios pendientes (aviso conocido de versión CLI 10.0.9 frente a Runtime 10.0.13).
- El npm audit anterior a INC-02 mostró cero vulnerabilidades conocidas. React Doctor se descargó en modo temporal por autorización del usuario; no se agregó al manifiesto del proyecto.
- `dotnet-ef` global 10.0.9 difiere de EF Runtime 10.0.13; migración generada con `--no-build` y aviso de diferencia, sin actualizar herramienta global.

## Archivos principales

- Dominio: `src/DeveloperControlCenter.Domain/WorkMemory.cs`
- Contrato/validación: `src/DeveloperControlCenter.Application/WorkMemory/CheckpointContract.cs`
- Persistencia y migración: `src/DeveloperControlCenter.Infrastructure/Persistence`
- API: `src/DeveloperControlCenter.Api/WorkSessionEndpoints.cs`
- UI: `src/frontend/src/features/work-sessions`
- Pruebas: `tests/DeveloperControlCenter.UnitTests/CheckpointContractTests.cs`, `tests/DeveloperControlCenter.IntegrationTests/WorkMemoryApiTests.cs`

## Próximos pasos

- No se inició ni se integró INC-03.
- INC-03 permanece fuera de alcance.

## Credenciales

No guardar tokens, contraseñas, claves ni contenido sensible en este checkpoint.
