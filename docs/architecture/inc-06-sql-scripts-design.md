# Borrador de diseño INC-06 — Registro y control de scripts SQL

**Estado:** propuesta para revisión. No implementar hasta recibir aprobación explícita.  
**Límites:** SQLite local como catálogo; ninguna conexión a SQL Server; ningún script, comando, procedimiento o workflow será ejecutado.

## Objetivos

- Registrar scripts SQL locales y versiones identificadas con SHA-256.
- Asociar scripts a un proyecto, opcionalmente a un componente, repositorio y release.
- Expresar dependencias y orden de una release sin inferir orden por nombre de archivo.
- Registrar estados y evidencias declarados por ambiente sin afirmar ejecución verificada.
- Mostrar cambios detectados en archivos fuente y scripts pendientes por ambiente.
- Preservar historial y hacer idempotentes las operaciones que agregan eventos.

## Modelo propuesto

Todas las entidades permanecen en Domain; Application define casos de uso y contratos; Infrastructure implementa EF Core/SQLite y lectura local acotada; API solo valida HTTP y compone casos de uso.

| Entidad | Responsabilidad |
| --- | --- |
| `SqlScript` | Identidad lógica estable dentro de un proyecto: nombre, clave estable, tipo, estado activo y asociaciones locales. No representa una versión de contenido. |
| `SqlScriptRevision` | Revisión inmutable del contenido: SHA-256 de bytes originales, tamaño, encoding detectado/declarado, fecha de registro y ruta relativa de origen como snapshot. No ejecutar ni normalizar antes de calcular el hash. |
| `SqlScriptRepository` | Asociación opcional con repositorio existente y ruta relativa; una sola asociación lógica por script/repo/ruta. |
| `ReleaseSqlScript` | Inclusión de una revisión exacta en una release existente, con ordinal explícito y snapshots del nombre/ruta/hash. Asociable a componente existente si corresponde. |
| `ReleaseSqlScriptDependency` | Arista entre inclusiones de la misma release: prerequisito → dependiente. Rechaza autorreferencia, ciclos y referencias cruzadas de release. |
| `SqlScriptExecution` | Declaración histórica de que un script de una release se intentó en un ambiente existente; no es evidencia de ejecución remota autenticada. Guarda clave idempotente, hash del payload y snapshots de hash/ruta/ambiente. |
| `SqlScriptExecutionEvent` | Eventos append-only de estado (`Planned`, `Started`, `Succeeded`, `Failed`, `Cancelled`, `Skipped`) con actor, fecha y notas sanitizadas. Correcciones agregan eventos. |
| `SqlScriptExecutionEvidence` | Evidencia declarativa append-only (texto limitado o referencia relativa validada a repositorio asociado); nunca lee ni abre la evidencia. |

### Identidad y contenido

`SqlScript` es identidad lógica; una modificación crea otro `SqlScriptRevision`, nunca actualiza la revisión anterior. SHA-256 se calcula sobre los bytes exactos leídos, antes de cualquier conversión de finales de línea o encoding. Un mismo hash para la misma identidad se trata como revisión repetida, no duplicada. El mismo contenido puede pertenecer a distintas identidades lógicas.

**Propuesta de privacidad:** no almacenar el cuerpo SQL en SQLite por defecto. Mantener hash, metadatos y una ruta relativa segura; el contenido histórico sigue en el repositorio local. Esto evita copiar secretos o datos sensibles a la base y reduce su exposición. Tradeoff: el catálogo puede probar igualdad/diferencia por hash pero no reconstruir contenido antiguo si la fuente se borra. Requiere confirmar si el usuario necesita snapshots de texto SQL antes de implementar.

## Descubrimiento y detección de modificaciones

1. La persona elige un `Repository` ya catalogado y una ruta o conjunto de rutas bajo su raíz autorizada.
2. El adaptador resuelve ruta canónica y verifica contención dentro de la raíz y del repositorio asociado; rechaza rutas absolutas externas, traversal, enlaces simbólicos y junctions por defecto.
3. Lee solo bytes de archivos con extensión/configuración permitida, con tamaño máximo; no interpreta plantillas ni ejecuta archivos.
4. Calcula SHA-256 y compara con la última revisión registrada. Sin cambio: resultado sin mutación; hash distinto: propone/agrega nueva revisión con idempotencia.
5. Error de acceso o desaparición conserva la revisión y asociaciones existentes, marcando el resultado de escaneo como inaccesible/no encontrado. Nunca elimina el catálogo.

La detección es bajo demanda o manual. No se recomienda un watcher en segundo plano en INC-06 inicial: agrega estados de carrera y consumo difícil de explicar. Hashes no se actualizan solo por cambio de fecha o nombre.

## Estados, pendientes y semántica de confianza

El estado por ambiente se deriva de eventos append-only de `SqlScriptExecution`, agrupados por release, script y ambiente. `Succeeded` significa **declarado exitoso por un actor local**; no prueba que SQL Server lo ejecutó, que terminó sin error ni que el esquema esperado quedó instalado.

Para detectar pendientes, comparar la revisión exacta incluida en la release activa con el último éxito **declarado** para esa identidad en el ambiente. Resultados propuestos: `Pending`, `DeclaredSucceeded`, `DeclaredFailed`, `InProgress`, `NotApplicable` y `Unknown`. Una release/script sin evidencia de estado queda `Unknown` o `Pending`, nunca se considera instalada por inferencia. Un intento posterior fallido/cancelado/inconcluso indica incertidumbre aunque haya un éxito anterior.

La comparación es neutral; no impone que QA, UAT y Producción estén sincronizados. El hash reportado es el hash incluido/declarado, no un hash consultado al servidor remoto.

## Contratos HTTP propuestos

- `GET /api/sql-scripts?projectId=&componentId=&repositoryId=&text=` — buscar catálogo.
- `POST /api/sql-scripts` — registrar identidad lógica y asociaciones locales existentes.
- `POST /api/sql-scripts/{id}/scan` — leer/rastrear rutas relativas explícitas y detectar hash; nunca ejecuta.
- `GET /api/sql-scripts/{id}/revisions` — lista inmutable de revisiones.
- `POST /api/sql-scripts/{id}/revisions` — registrar una huella/revisión obtenida de fuente autorizada.
- `GET /api/releases/{releaseId}/sql-scripts` y `POST ...` — listar/incluir revisión exacta, ordinal, componente y dependencias.
- `GET /api/sql-scripts/environments?releaseId=&environmentId=` — proyección de estados, pendientes e incertidumbre.
- `POST /api/sql-scripts/executions` — registrar declaración de intento por ambiente/revisión exacta.
- `POST /api/sql-scripts/executions/{id}/events` — anexar transición permitida con clave idempotente.
- `POST /api/sql-scripts/executions/{id}/evidence` — anexar evidencia declarativa, con validación de ruta relativa si aplica.
- `GET /api/sql-scripts/history?projectId=&repositoryId=&environmentId=&from=&to=` — historial consultable.

Los nombres finales pueden ajustarse a las rutas de releases existentes, manteniendo un módulo API coherente y evitando dos recursos que pretendan poseer `Release` o `EnvironmentConfiguration`.

## Integridad e idempotencia

- Unicidad lógica propuesta: `(ProjectId, ScriptKey)`; asociación fuente única `(RepositoryId, normalized relative path)` cuando hay repositorio.
- Revisión única `(SqlScriptId, Sha256)`; hash exactamente 64 caracteres hexadecimales.
- Inclusión única `(ReleaseId, SqlScriptId)` salvo decisión explícita que permita varias revisiones del mismo script en una release.
- Orden único `(ReleaseId, Ordinal)`; no duplicar ordinales.
- Dependencia única `(PrerequisiteReleaseSqlScriptId, DependentReleaseSqlScriptId)` y validación de DAG acíclico en Application.
- Eventos/evidencias con clave idempotente única por ejecución y huella canónica del payload. Misma clave/payload devuelve el registro previo; distinta huella da HTTP 409.
- Restricciones únicas SQLite, transacción y, si se conserva el patrón de INC-05, triggers para impedir update/delete de revisiones, eventos y evidencias.
- Releases cerradas no permiten cambiar inclusiones, hashes ni dependencias; correcciones generan nueva release.

## Seguridad y errores

- El registro no requiere SQL Server ni credenciales. Secretos nunca se guardan en SQLite, frontend, logs o evidencias.
- Validar claves de identidad, longitud, encoding, extensión y tamaño; no incluir contenido SQL en errores/logs.
- Texto de notas/evidencias se sanitiza y limita, al igual que Markdown existente; rutas son relativas a repositorios asociados y nunca se usan como rutas libres de request.
- Estados inválidos o transiciones terminales dan 400; conflicto de clave idempotente da 409; entidades inexistentes o fuera de proyecto dan 404/400 según contrato; archivos inaccesibles se reportan por elemento sin borrar datos; cancelación no revierte revisiones previas ya confirmadas.
- Las operaciones se limitan al catálogo local y lectura de archivos autorizados. No hay conexiones, consultas ni cambios remotos.

## Pruebas propuestas

- Calcular hash en contenido idéntico con CRLF/LF distintos, UTF-8 BOM y UTF-16; comparar bytes sin normalización.
- Revisión nueva por modificación, repetición idempotente y preservación de historial anterior.
- Ruta dentro/fuera del repo, traversal, junction/symlink, archivo grande, encoding inválido, archivo inaccesible y ruta movida.
- Repositorio/proyecto/componente inexistente o cruzado; asociación opcional de componente.
- Dependencias válidas, ciclos, auto-dependencia, orden determinista, dependencias en release diferente.
- Intento por ambiente con cambios permitidos/negados, duplicados, idempotencia igual/distinta, release cerrada y evidencia append-only.
- Proyección de pendientes con sin datos, éxito declarado, fallo posterior, revisión nueva/modificada y releases con datos parciales.
- Persistencia SQLite temporal, reinicio de host, migración incremental y pruebas API en pipeline HTTP real.
- Afirmar en cada suite que ningún script fue ejecutado ni se abrió una conexión SQL Server.

## Orden de implementación sugerido

1. Confirmar identidad y política de conservar (o no) el cuerpo SQL; aprobar estados/transiciones.
2. Dominio, contratos Application y reglas de DAG/idempotencia con pruebas unitarias.
3. Persistencia EF Core, restricciones/triggers y migración incremental; pruebas SQLite/reinicio.
4. Adaptador de lectura/hashing seguro y pruebas de rutas/archivos.
5. API del catálogo y releases, luego proyecciones por ambiente e historial.
6. React para catálogo, revisiones, dependencias, registros declarados e indicadores de pendientes.
7. Documentación de seguridad, ADR, checkpoint y validaciones completas.

## Decisiones solicitadas para revisión

1. ¿Aprobar hash de bytes exactos y no almacenar el cuerpo SQL por defecto, o se requiere preservar snapshots SQL dentro de SQLite?
2. ¿Una release puede incluir más de una revisión del mismo `SqlScript` (por ejemplo, parche ordenado), o debe ser única por identidad lógica?
3. ¿`Skipped` es un evento/resultado explícito necesario, o un script omitido debe permanecer `Pending`/`NotApplicable` con justificación?
4. ¿El catálogo inicial debe permitir scripts fuera de repositorios existentes mediante importación controlada, o limitarse a repositorios inventariados?

No se ha implementado ninguna entidad, migración, endpoint ni pantalla de INC-06.
