# Developer Control Center 0.1.4 — candidato portable

## Cambios incluidos respecto a 0.1.2

- Diagnóstico de sincronización GitHub por repositorio y operación, con historial de ejecuciones y resultados parciales.
- Recuperación selectiva, catálogo de repositorios y selección persistente de repositorios monitorizados.
- Sincronización en segundo plano con concurrencia controlada, progreso, cancelación e idempotencia.
- Durabilidad de trabajos y recuperación después de interrupciones abruptas.
- Promoción segura de SQLite corregida: backup online, migración sobre staging, validación de integridad y referencias, checkpoint WAL completo y promoción controlada en Windows.
- Apagado seguro de la cola GitHub cuando el host no alcanza readiness.

La versión 0.1.3 introdujo el esquema SQLite de 19 migraciones frente a las 14 de 0.1.2. La versión 0.1.4 conserva las mismas 19 migraciones y no agrega migraciones. La corrección de promoción fue certificada en fixtures SQLite temporales y la regresión acumulada reportó 196/196 pruebas aprobadas. La prueba de cancelación con escritor SQLite tuvo dos fallos intermitentes en ejecuciones iniciales del agente y pasó aislada y dentro de la suite manual de Windows; la causa no está demostrada y permanece como riesgo residual.

## Seguridad, actualización y rollback

Antes de actualizar desde 0.1.2 o 0.1.3, cierra DCC y crea/valida un backup consistente de SQLite, incluyendo transacciones confirmadas en WAL. La aplicación mantiene la ruta de datos Personal, configuración local y los identificadores existentes de Windows Credential Manager. No se distribuyen bases ni credenciales.

Una base migrada a 19 no debe abrirse con 0.1.2. 0.1.3 conoce el esquema 19 de 0.1.4 y puede utilizarse para volver al binario anterior; conserva siempre la base actual y el backup. Si necesitas volver a 0.1.2, usa deliberadamente una copia compatible previa a la migración en una ruta separada. DCC no restaura ni reemplaza bases automáticamente.

## Limitaciones conocidas

- La certificación corporativa real de GitHub permanece pendiente; este candidato no certifica repositorios privados, permisos efectivos ni datos corporativos.
- El benchmark durable de 276 repositorios había mostrado latencias superiores a la referencia histórica; no se repitió en esta corrección porque el motor de sincronización no cambió. La causa del riesgo de rendimiento sigue sin determinarse.
- La ejecución de cancelación SQLite fue intermitente durante la certificación acumulada; se documentaron tanto los fallos iniciales como las ejecuciones posteriores aprobadas. No se atribuye una causa sin evidencia.
- Este archivo describe un candidato para certificación portable. No constituye aprobación de distribución ni certificación de ejecución del ZIP.
