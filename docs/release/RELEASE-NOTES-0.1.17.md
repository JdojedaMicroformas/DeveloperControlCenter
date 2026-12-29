# Developer Control Center 0.1.17 — Release Notes

## Cambios principales

- **Auto-escaneo periódico local:** servicio en segundo plano (`InventoryAutoScanScheduler`) que re-escanea automáticamente las raíces autorizadas cada 15 minutos (configurable vía `Automation:LocalScanIntervalMinutes` y `Automation:InitialScanDelaySeconds`), evitando colisiones con escaneos manuales y re-evaluando alertas locales al finalizar.
- **Bandeja del sistema inteligente (`DeveloperControlCenter.Launcher`):**
  - Opción opt-in **Iniciar con Windows** (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) con arranque silencioso en bandeja (`--tray`).
  - Acceso rápido **Ver alertas** y tooltip dinámico acotado a `<= 63` caracteres con resumen de alertas críticas/activas y repositorios con cambios pendientes.
  - Notificaciones nativas de Windows únicamente cuando aparecen nuevas alertas críticas (sin repeticiones), abriendo directamente `http://127.0.0.1:5191/#alerts` al hacer clic.

## Compatibilidad de datos

- Sin cambios de esquema en SQLite (conserva las 19 migraciones de `0.1.3`–`0.1.16`).
- Conserva la base Personal en `%LOCALAPPDATA%\DeveloperControlCenter\personal.db` y las credenciales de Windows Credential Manager.
