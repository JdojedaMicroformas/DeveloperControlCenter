# REL-02A.4 — Actualización Personal a 0.1.2

**Dictamen: ACTUALIZACIÓN COMPLETADA**

## Identificación y respaldo

- Paquete: `DeveloperControlCenter-win-x64-0.1.2.zip`.
- SHA-256 verificado antes de extraer: `BB5A17CB8B3D6DBB572E621C8AA85343597CD0B1B0137C4E02982C364DF6EA39`.
- Commit fuente del paquete: `8aaae56815ca5aa3ca5f55129489e3416fff2762`.
- Instalación anterior conservada: `%USERPROFILE%\Downloads\DeveloperControlCenter-win-x64-0.1.1\DeveloperControlCenter`.
- Instalación nueva: `%USERPROFILE%\Downloads\DeveloperControlCenter-win-x64-0.1.2\DeveloperControlCenter`.
- Perfil confirmado en ambas configuraciones: `Personal`.
- Ruta efectiva de datos: `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; las variables de entorno que pudieran redirigir el perfil o su ruta estaban vacías al inicio. Para el proceso de prueba se inyectó esa misma ruta absoluta explícitamente, solo en el proceso hijo.
- Respaldo SQLite creado mediante Online Backup API, bajo el lock exclusivo de DCC: `%LOCALAPPDATA%\DeveloperControlCenter\backups\personal-before-0.1.2-8495c9ae593049efb6832e292993cf5d.db`.
- Tamaño del respaldo: 974,848 bytes. SHA-256: `70835B2F1C0ED3D08B80F5FB5469C87D9B8F1713B29CAC66ED494F9EEEA45277`.
- La instalación 0.1.1 no fue reemplazada. El respaldo no incluye Windows Credential Manager.

El respaldo y la base activa se abrieron en modo de solo lectura para verificaciones. Antes del inicio: `integrity_check=ok`, cero filas de `foreign_key_check`, 14 migraciones en ambos archivos y conteos iguales en las 58 tablas comparadas.

## Primer inicio y persistencia

El launcher 0.1.2 se ejecutó desde su carpeta extraída, en Production y con SQLite Personal apuntada explícitamente. Se usó el modo smoke del launcher: aloja la interfaz real y se cierra automáticamente a los 30 segundos. Esto permitió evitar el primer tick de 60 segundos del sincronizador Jira.

| Comprobación | Resultado |
|---|---|
| Proceso publicado y listener | PID del launcher propietario de `127.0.0.1:5191` |
| `GET /health` | HTTP 200 |
| `GET /` | HTTP 200; HTML de React |
| Asset JavaScript publicado | HTTP 200 (`/assets/index-DfeRf0Xi.js`) |
| `GET /api/projects/` | HTTP 200; cero proyectos antes y después; sin duplicados |
| `GET /api/github/installations` | HTTP 200; una instalación guardada reconocida localmente |
| Credential Manager | La entrada correspondiente a esa instalación existe. Se consultó únicamente su presencia; el valor secreto no se leyó, imprimió ni modificó. El prefijo y formato del identificador de credencial no cambiaron entre el commit base 0.1.1 (`e5ad31e`) y el commit fuente 0.1.2. |
| Apagado | El log redactado registra `smoke-complete` y `shutdown-complete`; host, listener y lock quedan liberados. El proceso terminó y el puerto 5191 quedó libre. |

La base posterior conserva `integrity_check=ok`, cero violaciones de claves foráneas, las mismas 14 migraciones (IDs comparados exactamente) y los mismos conteos en 57 de 58 tablas. La única diferencia es `AlertEvaluationRuns`, de 141 a 143, por las dos evaluaciones locales iniciadas por el scheduler de alertas al arrancar las dos pruebas smoke. No se añadieron proyectos ni instalaciones GitHub, ni hubo cambios de esquema. Tras el cierre se pudo adquirir el lock exclusivo DCC y abrir el archivo SQLite con un handle de solo lectura y `FileShare.None`, confirmando que no quedaban procesos con el archivo abierto.

El log de arranque no muestra errores de inicio o apagado. La consola sí mostró advertencias EF Core sobre consultas que cargan varias colecciones sin `QuerySplittingBehavior`; no impidieron el arranque ni las respuestas HTTP.

## Sincronización y credenciales

- No se llamó a los endpoints de prueba o sincronización de GitHub ni a servicios de Jira.
- No se ejecutaron operaciones remotas. GitHub fue consultado únicamente mediante `GET /api/github/installations`, que devuelve metadatos locales almacenados.
- Antes y después había cero conexiones Jira configuradas. El scheduler Jira no tenía destinos.
- La consulta de Credential Manager comprobó solamente que existe la entrada asociada al ID local de instalación. No se recuperó el blob privado.
- La integración GitHub **no queda certificada por este procedimiento**. La certificación real requiere autorización independiente para las consultas remotas.

## Reversión

1. Cerrar DCC 0.1.2 desde la bandeja y confirmar que termina el proceso, que 5191 queda libre y que se libera el lock.
2. Conservar la carpeta 0.1.2, la carpeta 0.1.1 y el respaldo; no borrar ni reemplazar bases o sidecars manualmente.
3. Como no se aplicaron migraciones y la base sigue en el esquema de 14 migraciones, se puede volver a iniciar el ejecutable 0.1.1 contra el perfil Personal existente, tras verificar que el puerto y el lock están libres.
4. Si 0.1.2 presenta un error de datos, detener el uso y validar el respaldo. **No restaurar automáticamente** ni sobrescribir la base activa; la restauración requerirá una decisión y procedimiento separados.

## Evidencia y alcance

Las verificaciones de proceso, puerto, respuestas HTTP y Credential Manager se ejecutaron en Windows normal. La validación SQLite utilizó exclusivamente Microsoft.Data.Sqlite en modo de solo lectura y el lock DCC; no se consultaron secretos ni datos remotos. No se abrió el navegador para una inspección visual y no se inició sincronización.

La evidencia de empaquetado y las pruebas automatizadas del candidato permanecen en `docs/verification/REL-02A.3-portable-candidate.md`. Esta actualización no reconstruyó ni modificó el ZIP.

Commit documental: se registra en Git con este informe.
