# Developer Control Center 0.1.12 — Release Notes

## Cambios principales (Experiencia Multi-Proyecto y UX)

- **Selector global de Proyecto (`Project Switcher`):** selector persistido en la barra superior (`Todos los proyectos` o un proyecto específico) sincronizado automáticamente con Dashboard/Alertas, Inventario, Sesiones Codex, Jira, GitHub, Deployments y SQL scripts, además de integrarse con `Ctrl+K`.
- **Semáforo de salud y guía rápida:** cada proyecto en el Dashboard muestra su estado (**Saludable**, **Atención**, **Crítico**) y una guía interactiva de 4 pasos para completar su configuración.
- **Mensajes y etiquetas claros:** el `403 Forbidden` al abrir un repositorio fuera de carpetas de escaneo autorizadas ahora devuelve un mensaje explicativo claro, y el botón de abrir carpeta en español muestra **Abrir**.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.11`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
