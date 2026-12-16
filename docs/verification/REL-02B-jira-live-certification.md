# REL-02B — Validación de lectura real Jira Cloud

8 de diciembre de 2026, hora de Ciudad de México. DCC Personal 0.1.6. El usuario configuró una conexión autorizada con token de usuario con scopes y autorizó la consulta de una incidencia concreta. La evidencia conserva resultados y conteos redactados.

| Comprobación | Evidencia |
| --- | --- |
| J-A01, conexión y `/myself` | La prueba de conexión local respondió HTTP 200 y `Connected`. La identidad remota llegó con identificador presente y se omitió del informe. |
| J-A04, incidencia y proyectos | El flujo de importación de DCC completó la lectura de la incidencia y la búsqueda de proyectos, devolviendo HTTP 200 en loopback. Se comprobó la coincidencia de la clave solicitada, la conexión y el proyecto cacheado. El estado de la incidencia estaba presente. |
| Caché | GET local HTTP 200. Un registro exacto, con el mismo identificador que devolvió la importación. |
| Cotejo manual | El usuario reportó que la prueba fue exitosa después de la solicitud de comprobar proyecto y estado en Jira y DCC. |
| Reapertura de la caché | El launcher 0.1.6 se reinició en modo de comprobación con las conexiones externas dirigidas a un proxy local sin listener. Health y caché respondieron HTTP 200. La misma base devolvió un único resultado con el mismo identificador, cotejado con la huella de la fila antes de reiniciar. |
| Cierre e integridad | El modo de comprobación registró `shutdown-complete`. Se confirmó la liberación del puerto y del lock. SQLite devolvió `integrity_check=ok` y cero errores de claves foráneas. |

La ejecución duró 12,947 s de extremo a extremo. Los códigos registrados corresponden a la API local de DCC. El token permaneció en el flujo de credenciales de la aplicación. No se guardaron cuerpos remotos, valores de autorización ni contenido de la incidencia. En esta campaña se invocaron la prueba de conexión y la importación puntual de la incidencia, sin disparar una sincronización general.

**Dictamen: completado para el alcance Personal autorizado.** Autenticación, lectura de la incidencia y su proyecto, y reapertura de la caché verificadas. La evidencia de errores 401, 403, 429, 503, alcance vacío, timeout y paginación de incidencias proviene de la suite simulada. La integración a develop queda sujeta a revisión y autorización.
