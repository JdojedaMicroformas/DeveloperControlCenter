# Developer Control Center 0.1.10 — Release Notes

## Cambios principales (UI / UX)

- **Sistema de diseño unificado y tema Claro / Oscuro:** tokens semánticos globales (`tokens.css`), escala tipográfica legible y selector de tema persistido en `localStorage` con detección inicial del sistema.
- **Nuevo Shell y navegación:** sidebar agrupado y colapsable con iconos SVG, badge de alertas activas/críticas, topbar fija translúcida y navegación sincronizada con el hash de la URL.
- **Modales accesibles:** se reemplazaron todos los `window.prompt()` y `window.confirm()` nativos en Alertas y GitHub, y se movieron los formularios de alta/configuración en Projects & repositories, Codex sessions, Jira, GitHub y SQL scripts a modales limpios.
- **Tabs y menor densidad visual:** Deployments y SQL scripts se organizaron en tabs claras y toasts auto-descartables con botón de cierre.
- **Homologación total:** las 7 pantallas comparten la misma paleta, controles, foco accesible y soporte completo de modo claro y oscuro, manteniendo cero dependencias npm adicionales.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.9`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
