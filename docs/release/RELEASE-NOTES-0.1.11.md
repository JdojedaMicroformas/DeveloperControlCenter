# Developer Control Center 0.1.11 — Release Notes

## Cambios principales (Productividad y UX)

- **Command Palette (`Ctrl+K`):** búsqueda rápida global desde la topbar o teclado para saltar a secciones, alternar tema/idioma y buscar proyectos, repositorios, sesiones abiertas de Codex y alertas activas.
- **Dashboard interactivo:** KPIs y tarjetas de proyecto clicables para navegar directo a cada módulo, anillo SVG de cobertura de fuentes y *skeletons* de carga inicial.
- **Codex sessions mejorado:** renderizado seguro de Markdown (puro en React, sin HTML activo) con bloques de código copiables y plantillas rápidas de checkpoint (*Cierre de día*, *Antes de refactor*, *Investigación*).
- **Acciones rápidas en repositorios:** copiado de ruta y rama al portapapeles con confirmación visual inmediata.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.10`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
