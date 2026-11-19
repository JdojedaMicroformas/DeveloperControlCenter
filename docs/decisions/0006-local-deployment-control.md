# ADR 0006: Control local de releases y despliegues

- Estado: Aceptada para INC-05
- Fecha: 2026-11-19

## Contexto

Developer Control Center debe conservar historial de versiones por componente y ambiente, incluso cuando los intentos sean parciales, fallen o se reviertan. Registrar un resultado declarado no demuestra por sí solo qué artefacto quedó ejecutándose.

## Decisión

- Mantener ambientes y componentes bajo `Project`; `ProjectComponentRepository` referencia repositorios existentes.
- Usar `Release` y `ReleaseComponent` para agrupar componentes y snapshots de nombre/tipo.
- Guardar por separado `SourceCommitSha`, `ArtifactVersion`, `ArtifactHashSha256` y `ArtifactIdentifier`. Un commit de origen no identifica por sí mismo el artefacto desplegado.
- Representar cada intento, incluido cada rollback, como `DeploymentAttempt`. Las transiciones y asociaciones a rollback se registran en eventos append-only.
- Guardar eventos, evidencias y verificaciones como registros históricos con claves de idempotencia, huella de payload e índices únicos. Triggers SQLite impiden su modificación y eliminación.
- Una aprobación requiere que el intento tenga resultado declarado exitoso, evidencia perteneciente al mismo intento y al menos un identificador observado coincidente con la identidad declarada, sin discrepancias entre campos comparables.
- `Manual` representa una verificación realizada por una persona. `DeclaredAutomationEvidence` representa evidencia que una persona declara haber revisado. INC-05 no tiene proveedor para autenticar al emisor de una automatización y rechaza `AuthenticatedAutomation`; no ejecuta verificaciones.
- La matriz conserva la última aprobación como dato histórico, pero reporta incertidumbre cuando existe un intento posterior o falta verificación del último intento. Nunca afirma que una versión siga ejecutándose solo por una verificación anterior.
- La comparación entre ambientes es descriptiva. Diferencias e información incompleta no se clasifican como errores automáticamente.
- Evidencias de archivo guardan solo rutas relativas normalizadas bajo un repositorio asociado; la aplicación no abre ni lee esos archivos. Referencias externas solo admiten HTTPS en GitHub y Atlassian.
- Desactivar ambientes/componentes es reversible y no borra snapshots ni historial. Releases cerradas quedan bloqueadas en servicio y por triggers SQLite.

## Consecuencias

El historial se puede recuperar desde SQLite y soporta despliegues por componente. La confianza depende de la calidad de la evidencia ingresada localmente. INC-05 no autentica personas ni proveedores de CI, no consulta servidores y no ejecuta despliegues ni verificaciones.
