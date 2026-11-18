# Convenciones de Developer Control Center

- Mantener Domain libre de referencias a infraestructura, frameworks web y persistencia.
- Application expresa casos de uso y contratos; Infrastructure implementa adaptadores.
- API compone dependencias y expone HTTP, sin reglas de negocio en endpoints.
- Mantener los módulos de frontend independientes bajo `src/frontend/src/features`.
- Usar nullable reference types y nombres descriptivos en inglés para símbolos públicos.
- Agregar pruebas unitarias para reglas y pruebas de integración para contratos HTTP y persistencia.
- No incluir secretos, bases de datos locales, tokens ni archivos `.env` en Git.
- Registrar decisiones arquitectónicas relevantes en `docs/decisions`.
- Cada sesión Codex que cambie el repositorio debe guardar un checkpoint redactado y sin credenciales en `.checkpoints`.
- El inventario solo inspecciona roots elegidos por el usuario, usa Git local de solo lectura y nunca ejecuta contenido de repositorios.
- No seguir enlaces o junctions por defecto. La apertura del Explorador debe usar un ID catalogado validado bajo una raíz autorizada, nunca una ruta libre de la petición.
- Mantener la identidad `Project` separada de `Repository`; proteger el inventario existente cuando un escaneo sea parcial o inaccesible.
- La memoria de trabajo se persiste en `WorkSession`, `WorkSessionRepository`, `Checkpoint` y revisiones append-only; una sesión puede vincular varios repositorios del proyecto.
- Versionar cambios al formato de checkpoint; no actualizar ni borrar revisiones existentes. No ejecutar comandos o contenido guardado como datos.
- Tratar Markdown como texto sin HTML activo, rechazar secretos conocidos y limitar referencias de archivo a rutas relativas bajo repositorios asociados; no leer esas rutas.
- Mantener tests reproducibles con SQLite temporal y comprobar recuperabilidad tras reiniciar el host.
