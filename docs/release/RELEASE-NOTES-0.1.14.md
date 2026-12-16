# Developer Control Center 0.1.14 — Release Notes

## Cambios principales (Flujo de cero fricción multi-proyecto)

- **Repositorios del proyecto directo en el Dashboard:** nueva tarjeta *Código del proyecto* mostrando cada repositorio (back y front) con su rama, estado Git, tecnologías, último commit y botones directos **VS Code**, **Terminal** y **Abrir**.
- **Pausa rápida (`Quick pause`):** nuevo botón en la barra superior (y acción en `Ctrl+K`) para guardar dónde te quedaste en 10 segundos antes de cambiar de proyecto; crea o reutiliza automáticamente una sesión abierta de Codex y guarda un checkpoint inmutable.
- **Entrega rápida (`Quick delivery`) en Deployments:** nuevo modal de 1 solo paso en releases activas que registra intento, inicio, éxito, evidencia y verificación manual opcional respetando el historial inmutable.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.13`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
