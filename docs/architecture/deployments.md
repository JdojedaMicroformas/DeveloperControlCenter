# Releases y despliegues locales (INC-05)

INC-05 registra intención, resultado declarado y evidencia de despliegues; no se conecta a servidores y no ejecuta comandos, SQL, IIS, workflows ni verificaciones.

## Modelo

`EnvironmentConfiguration` y `ProjectComponent` pertenecen a un proyecto. Un componente puede enlazar varios `Repository` existentes. `ReleaseComponent` guarda snapshots del nombre y tipo y distingue `SourceCommitSha`, `ArtifactVersion`, `ArtifactHashSha256` y `ArtifactIdentifier`. Las tareas Jira y los elementos de GitHub se asocian mediante sus entidades cacheadas y conservan snapshots de clave visible.

Cada intento es un `DeploymentAttempt` para un `ReleaseComponent` y un ambiente. Un rollback es un intento nuevo con `Kind=Rollback`, una referencia al intento que origina la reversión y una identidad de artefacto destino explícita. Nada sobrescribe intentos previos.

## Estado y confianza

El estado declarado transita `Planned → Started → Succeeded | Failed | Cancelled`; terminales requieren un nuevo intento. `Succeeded` significa que alguien declaró éxito y no implica verificación.

Una verificación aprobada requiere evidencia append-only asociada al intento, resultado declarado exitoso y al menos un campo de identidad observado que coincida con la declaración sin conflictos en los campos comparables. `Manual` registra verificación humana; `DeclaredAutomationEvidence` registra evidencia de automatización revisada manualmente. La variante `AuthenticatedAutomation` se rechaza porque INC-05 no autentica identidades CI.

La matriz presenta el último intento, el último éxito declarado, la última identidad observada con verificación aprobada, su fecha, confianza, intentos pendientes y verificaciones pendientes. Si existe un intento posterior sin una verificación suficiente, la versión histórica previamente verificada se conserva, pero el estado efectivo se marca incierto. Desactivar un ambiente o componente solo cambia su configuración activa.

## API

- `/api/deployments/environments`: listar/crear/configurar ambientes; `PUT /{id}/active` desactiva sin borrar.
- `/api/deployments/components`: listar/crear componentes y asociar repositorios; `PUT /{id}/active` desactiva sin borrar.
- `/api/deployments/link-options?projectId=…` ofrece tareas Jira y elementos GitHub cacheados que ya tienen asociación local con el proyecto. `/api/deployments/releases` lista/crea releases; permite agregar componentes, enlazar esos elementos y cambiar estado con clave idempotente.
- `/api/deployments/attempts`: crear intentos; `/{id}/events`, `/evidence` y `/verifications` agregan historia.
- `/api/deployments/releases/{id}/history` y `/matrix` consultan el historial y la matriz.
- `/api/deployments/compare?leftEnvironmentId=…&rightEnvironmentId=…` compara observaciones de dos ambientes del mismo proyecto.

Los eventos, evidencias y verificaciones requieren clave idempotente. Clave y contenido iguales devuelven el registro persistido; una clave reutilizada con contenido distinto responde HTTP 409. Las constraints únicas SQLite y una transacción respaldan estas operaciones.

## Seguridad y límites

No se guardan credenciales. Los valores textuales rechazan patrones conocidos de secretos. Rutas de evidencia deben ser relativas, normalizadas, sin segmentos de traversal, y apuntar a un repositorio enlazado al componente; nunca se leen. Referencias externas requieren HTTPS y hosts GitHub/Atlassian. Los elementos de Jira/GitHub son referencias locales cacheadas: INC-05 no llama esos servicios.

El estado de CI autenticado y una certificación real de despliegue no forman parte de INC-05. Las comparaciones no prescriben qué ambiente debe tener la versión más reciente.
