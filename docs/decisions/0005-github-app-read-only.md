# ADR-0005: GitHub App de solo lectura

- Estado: Aceptada para INC-04
- Fecha: 2026-11-18

## Contexto

Developer Control Center necesita consultar metadatos de repositorios privados autorizados, revisiones de PR y todos los estados de CI, incluidos Check Runs de GitHub Actions. Un fine-grained PAT no sirve para el alcance completo de Checks de repositorios privados y amplía la dependencia a una credencial personal.

## Decisión

Usar GitHub App e Installation access tokens. El usuario configura App ID e Installation ID y guarda la clave privada solo en Windows Credential Manager. El backend firma JWT RS256, intercambia el JWT por un token de instalación temporal y lo renueva antes de expirar. La instalación se limita a repositorios seleccionados y a permisos de repositorio `Metadata: read`, `Contents: read`, `Pull requests: read`, `Commit statuses: read`, `Checks: read` y `Actions: read`.

Los datos se consultan desde un adaptador GitHub independiente y se cachean en SQLite. La relación remota por ID estable no reemplaza `Repository` local. Las asociaciones a Jira se separan por estado sugerido/confirmado/descartado.

## Consecuencias

- La instalación de la App es más configuración que un token personal, pero permite consultas completas de checks privados con permisos mínimos de lectura.
- La emisión del token usa `POST` de autenticación; el resto de solicitudes de datos son `GET`.
- El token de instalación solo vive en memoria. La clave PEM se guarda mediante Windows Credential Manager y no se persiste en la base.
- La certificación automatizada demuestra contratos simulados; la prueba real requiere una instalación de App y repositorio privado autorizado.
- `RepositoryRemote` agrega múltiples URLs sin reemplazar la identidad local ni sus asociaciones.
