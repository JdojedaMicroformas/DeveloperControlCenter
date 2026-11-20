# Checkpoint — STAB-02A.1 recuperación SQLite

- Base de trabajo: commit `f6c9b13`; rama `feature/STAB-01-windows-startup`. `main` y `develop` no se modificaron; no existen remotos configurados.
- Implementados hooks de fallo configurables solo cuando entorno y perfil son Testing. Controles: excepción controlada (`Throw`) y pausa de proceso hijo (`Pause`). Production y Development reciben un injector no-op.
- Se cubrieron los seis puntos: `BeforeBackup`, `DuringBackup`, `DuringMigration`, `AfterStagingValidation`, `BeforeFileReplace` y `AfterFileReplace`.
- Inyección controlada: 6/6 escenarios aprobados. Caída abrupta de seis procesos hijos: 6/6 aprobados. El proceso principal de pruebas nunca se terminó.
- Cada proceso hijo recibió una base temporal GUID con esquema legacy, datos sintéticos, relación Project/Repository, y valores verificados con SHA-256. Se verificaron integridad, foreign keys, historial de migraciones, estado de backup/staging, recuperación y reinicio HTTP `/health`.
- `File.Replace` se ejecutó realmente en Windows. Después de promoción quedaron 14 migraciones, registros/relación/hash intactos, backup legacy válido y un reinicio HTTP exitoso sin backup adicional.
- Después de interrupción pre-promoción, el archivo activo permaneció byte-a-byte igual a la fixture legacy. Backup válido persistió cuando ya se había creado. Después de una caída inmediatamente post-Replace, la base activa tenía esquema nuevo válido y el backup legacy se conservó.
- En `DuringBackup`, la falla se inyecta después de crear el archivo destino exclusivo, antes de abrir/copiar páginas. La excepción controlada limpia solo ese destino parcial recién creado; la caída abrupta deja un archivo vacío no válido y la base fuente se conserva. No se terminó un proceso dentro de la llamada nativa de copia ni a mitad de páginas; esa ventana sigue pendiente.
- WAL: online backup incluyó transacción confirmada; staging se migró de forma independiente. Con `-wal`/`-shm` activos la promoción se bloqueó; no se borraron sidecars. Un segundo arranque continuó fallando de forma cerrada ante sidecars de la base WAL, preservando esquema legacy y contenido. La recuperación segura es backup online a una ruta nueva.
- Symlink: intento real sin elevación; `Directory.CreateSymbolicLink` fue denegado por Windows con `IOException`. No se cuenta como rechazo real aprobado; pruebas de rutas sintéticas permanecen. ACL real de solo lectura no se probó.
- Personal real no se abrió ni modificó. Fixtures de prueba usaron paths absolutos temporales. No se conectó a SQL Server.
- Recuperación manual documentada en `docs/verification/STAB-02A.1-sqlite-recovery.md`; no se implementó restauración automática.
- Validación final: build Release correcto, 0 warnings/0 errors; suite completa 133 aprobadas (41 unitarias, 92 integración); EF model check sin cambios, herramienta EF 10.0.9 frente runtime 10.0.13; `git diff --check` sin errores de whitespace.
- Resultado: PARCIAL. Quedan sin certificar la interrupción a mitad de la copia nativa, el symlink/junction real y una ACL de solo lectura.
- No avanzar a STAB-02B.
