# Developer Control Center 0.1.5

Candidato portable Windows x64 autocontenido.

## Cambios

- Discovery guarda el total de solicitudes HTTP junto con el detalle de operaciones. Incluye autenticación, páginas y reintentos de acuerdo con el contrato existente.
- Después del rollback de caché, la finalización de cancelación guarda Job y Run juntos. Agotar el presupuesto de escritura deja la ejecución pendiente de reconciliación al reiniciar. El endpoint devuelve 503 cuando no puede confirmar la solicitud.
- Un fallo transitorio al guardar el resumen de un Full ya confirmado reintenta solo ese resumen. La ejecución remota y la caché ya confirmada se conservan.
- La publicación mantiene el esquema SQLite de 19 migraciones. La compatibilidad evaluada es 19→19.

El código funcional certificado es `2f21213986b8f2d4deb117a68b2eabdc079e2c80`. Pasaron 208/208 pruebas (41 unitarias, 4 de launcher y 163 de integración), 10/10 repeticiones aisladas de cancelación y tres tandas de 54/54. La auditoría independiente verificó 40 fixtures SQLite. La corrección maneja contención acotada. El titular exacto del lock original quedó sin identificar.

## Actualización y reversión

1. Cerrar DCC normalmente desde la bandeja y confirmar que el proceso liberó el puerto y el lock.
2. Crear un respaldo consistente con SQLite Online Backup y verificar integridad, claves foráneas, migraciones y SHA-256. Conservar el ejecutable anterior.
3. Verificar el SHA-256 del ZIP y extraerlo en una carpeta nueva. Confirmar el perfil y la ruta de datos antes de iniciar. Verificar health, interfaz y los datos existentes.
4. Si se necesita volver a 0.1.4, cerrar 0.1.5 y conservar la base actual. Abrir el paquete anterior contra una copia independiente del respaldo compatible y comprobar integridad y datos. Compartir el número de migraciones no garantiza compatibilidad semántica para datos nuevos ni autoriza restaurar sobre la base activa.

La actualización Personal requiere autorización independiente. La certificación corporativa real sigue parcial. Quedan pendientes el Discovery real del nuevo binario, los permisos efectivos y la limitación por ausencia de Commit Status en los repositorios autorizados. Jira permanece fuera del alcance.
