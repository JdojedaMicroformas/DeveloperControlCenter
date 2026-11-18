# ADR 0003: Memoria persistente de sesiones de trabajo

- Estado: Aceptada
- Contexto: hace falta retomar trabajo local después de una interrupción sin leer bases internas de Codex ni depender del historial de conversaciones.
- Decisión: persistir `WorkSession` y sus repositorios asociados en SQLite; representar cada checkpoint por un agregado secuencial con revisiones append-only. Cada revisión mantiene `formatVersion`, Markdown, resumen y registros separados para decisiones, pendientes y evidencias. La API exporta un documento Markdown a partir de los registros persistidos.
- Idempotencia: una clave única por sesión identifica un checkpoint inicial; la huella del payload permite reconocer reintentos exactos. Las revisiones con contenido repetido no se duplican. Los índices únicos y triggers SQLite respaldan estas reglas.
- Seguridad: validar límites y enums, rechazar patrones comunes de secretos, eliminar HTML y esquemas URL activos y renderizar Markdown como texto. Evidencias de archivo requieren un repositorio asociado y ruta relativa sin traversal. La aplicación no lee el archivo ni ejecuta campos almacenados.
- Consecuencias: las revisiones originales se conservan tras correcciones; los datos sobreviven reinicios. Los filtros por texto usan el contenido guardado y el orden temporal de sesión se aplica en memoria por limitación de SQLite con `DateTimeOffset`.
- Fuera de alcance: leer bases privadas de Codex, automatizar comandos, Jira, sincronización remota e importación/exportación a formatos internos.
