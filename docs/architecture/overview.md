# Arquitectura inicial

Developer Control Center comienza como un monolito modular local. La API ASP.NET Core es el límite HTTP y el frontend React/Vite es el cliente de desarrollo local. SQLite almacena el estado de la aplicación mediante EF Core.

## Dependencias

`Domain` no depende de otros proyectos. `Application` depende de `Domain`. `Infrastructure` implementa persistencia y depende de `Application` y `Domain`. `Api` compone las capas y depende de `Application` e `Infrastructure`. Las pruebas unitarias y de integración comprueban lógica y contratos externos.

## Persistencia y ejecución

EF Core gestiona el esquema con migraciones versionadas. SQLite tiene perfiles separados: Development usa un archivo anclado al content root de la API, Personal usa `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y Testing requiere una ruta absoluta dentro de un directorio temporal exclusivo. Un resolvedor valida ambiente, perfil, canonicalización y reparse points antes de construir la conexión. El host aplica migraciones al iniciar después de completar su configuración. El factory de diseño usa SQLite en memoria. Para respaldos consistentes se usa SQLite online backup, no una copia directa de archivos con WAL activo. Consulta [ADR 0008](../decisions/0008-sqlite-isolation.md) y [guía de SQLite](sqlite-safety.md).

## Frontend

Los módulos de producto se organizan bajo `src/frontend/src/features`; componentes compartidos y configuración viven en carpetas separadas. Vite sirve el frontend durante el desarrollo.

El catálogo de INC-01 mantiene proyectos y repositorios en entidades independientes. Las raíces de escaneo son explícitas y el descubrimiento está acotado; consulta [inventario local](inventory.md) para algoritmo, endpoints y controles de seguridad.

La memoria de trabajo INC-02 guarda sesiones asociadas a proyectos y múltiples repositorios. Los checkpoints son agregados ordenados por sesión y cada corrección agrega una revisión inmutable con formato explícito y datos de decisiones, pendientes y evidencia. La exportación de contexto se genera desde SQLite y no lee los archivos referenciados. Consulta [ADR 0003](../decisions/0003-work-memory.md).

La integración Jira Cloud INC-03 mantiene `JiraInstance`, `JiraProject` y `JiraIssue` separados de `Project`, `Repository` y `WorkSession`. El identificador externo de una tarea es `(instancia Jira, issue ID)`. Asociaciones locales usan tablas puente. Application coordina credenciales, lecturas y sincronización; Infrastructure implementa REST v3, Credential Manager de Windows y caché EF Core; API define rutas HTTP delgadas y un programador local de sincronización. Consulta [ADR 0004](../decisions/0004-jira-read-only.md) y [guía Jira](jira-integration.md).

## Seguridad local

Los secretos van en configuración local no versionada o en el almacén de secretos de .NET. No se agregan integraciones externas en INC-00.
