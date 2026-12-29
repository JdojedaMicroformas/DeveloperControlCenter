# Developer Control Center 0.1.16 — Release Notes

## Cambios principales

- **Aviso de "Sin respaldo remoto" (GitHub):** la Cola de *Atención hoy*, la tarjeta *Repositorios del proyecto* en el Dashboard y la tabla de *Proyectos y repositorios* alertan automáticamente si algún repositorio local no tiene remoto configurado.
- **Servidor MCP local (`tools/dcc-mcp`):** integración estándar por `stdio` sin dependencias externas compatible con **Antigravity**, **Gemini CLI** y **Codex**, hablando exclusivamente con la API local (`http://127.0.0.1:5191`).

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.15`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
