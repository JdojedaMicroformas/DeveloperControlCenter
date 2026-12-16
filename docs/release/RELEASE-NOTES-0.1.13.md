# Developer Control Center 0.1.13 — Release Notes

## Cambios principales

- **Cola de "Atención hoy" en el Dashboard:** lista priorizada de acciones concretas (alertas críticas/activas con salto directo al episodio, repositorios con cambios locales o faltantes, conectores desactualizados y entregas fallidas/pendientes), filtrada por el proyecto activo y con estado *Todo al día*.
- **Abrir repositorios en VS Code y Terminal:** nuevos botones **VS Code** y **Terminal** junto a **Abrir** en la tabla de repositorios (`POST /api/repositories/{id}/open?target=explorer|vscode|terminal`), manteniendo la validación estricta por ID catalogado y carpeta de escaneo autorizada.
- **Ayuda integrada (`?`) y Opciones avanzadas:** botón de guía interactiva en la barra superior con atajos y saltos directos por módulo; bloques colapsables de *Opciones avanzadas* en Deployments y Políticas de despliegue.
- **Gestión de proyectos con descripción:** tarjeta de proyectos en *Proyectos y repositorios* con creación/edición de nombre y descripción, sincronizada con el selector global y visible en el Dashboard.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.12`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
