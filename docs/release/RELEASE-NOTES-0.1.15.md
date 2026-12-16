# Developer Control Center 0.1.15 — Release Notes

## Cambios principales (Despliegues simplificados)

- **Configuración rápida en 1 clic:** proyectos sin ambientes o componentes muestran un banner con botones directos para crear los ambientes estándar (`TEST · QA · UAT · PROD`) e importar automáticamente sus repositorios locales como componentes (detectando Frontend/Backend y vinculando el repositorio).
- **Botón siempre visible `＋ Registrar despliegue`:** desde cualquier proyecto configurado permite registrar un despliegue en 1 solo paso (elige componente, ambiente, versión y nota); crea o reutiliza la versión activa, incluye el componente y registra intento, éxito, evidencia y verificación manual automáticamente.
- **Mensajes de estado corregidos:** ya no se muestra el aviso de "activar borrador" cuando la versión ya está activa.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.14`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
