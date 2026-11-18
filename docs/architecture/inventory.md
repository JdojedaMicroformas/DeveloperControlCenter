# Inventario local de proyectos y repositorios

## Modelo

- `Project` agrupa repositorios con una relación opcional; cada `Repository` conserva su identidad, ruta, metadatos Git y estado por separado.
- `ScanRoot` representa una carpeta autorizada por la persona usuaria y fija profundidad, máximo de carpetas y seguimiento explícito de enlaces.
- `RepositoryTechnology` normaliza las tecnologías observadas por repositorio.
- La ruta completa normalizada tiene un índice único con colación sin distinción de mayúsculas para las rutas Windows.

## Descubrimiento

El recorrido es iterativo, acotado por profundidad (1–20) y número de carpetas (1–50,000), y evita `.git`, `node_modules`, `bin`, `obj`, `.vs`, `dist`, `build`, `target` y `.next`. No acepta rutas UNC. Reconoce `.git` como carpeta o archivo, por lo que detecta worktrees. Los directorios anidados siguen inspeccionándose.

Los enlaces y junctions bajo la raíz se omiten por defecto. Si se habilita su seguimiento, solo se sigue un destino cuya ruta canónica permanezca dentro de la raíz. Una raíz que sea por sí misma un enlace debe configurarse por su destino.

Para leer metadatos se usan comandos Git directos con lista de argumentos, sin shell: raíz, remoto, rama, último commit y `status`. La raíz informada por Git debe coincidir con la carpeta candidata y un `.git` que sea enlace no se acepta. Se desactiva `core.fsmonitor`, se impiden prompts y se establece un timeout. No se ejecutan hooks, scripts, tareas de build ni comandos npm. Las tecnologías se infieren de nombres de configuración y, para React, de dependencias declaradas en `package.json` leído como JSON.

## Persistencia y errores

Cada escaneo completo actualiza los repositorios encontrados. Las rutas anteriores que ya no aparecen se conservan como `Missing`. Si la raíz no se puede recorrer o hubo errores en subcarpetas, el inventario previo no se marca como ausente. Escaneos repetidos actualizan por ruta y no duplican registros.

Los trabajos de escaneo y su cancelación viven en memoria mientras la API está abierta. La coordinación serializa los escaneos para evitar carreras de deduplicación entre raíces solapadas. Los proyectos, raíces y repositorios sí se guardan en SQLite y se recuperan al reiniciar.

## Apertura de carpetas

La API recibe un ID de repositorio, nunca una ruta arbitraria. Solo abre carpetas existentes registradas bajo una raíz que haya sido escaneada y continúe accesible. Rechaza rutas fuera de las raíces y componentes que ahora sean enlaces/junctions. En Windows inicia `explorer.exe` con un argumento de ruta separado, sin `cmd.exe` ni shell.

## Rutas HTTP

- `GET/POST/PUT/DELETE /api/projects`
- `GET/POST/PUT/DELETE /api/scan-roots`
- `POST /api/scan-roots/{id}/scans`
- `GET/DELETE /api/scans/{id}` para consultar o cancelar
- `GET /api/repositories` con `search`, `projectId`, `technology` y `status`
- `PUT /api/repositories/{id}/project`
- `POST /api/repositories/{id}/open`
