# REL-02A.14D.4 — Actualización Personal a 0.1.6

Campaña del 30 de noviembre de 2026. El usuario autorizó por separado actualizar Personal de 0.1.4 a 0.1.6 con la SQLite existente y dejó Discovery real fuera de esta ejecución.

## Paquete y respaldo

| Comprobación | Resultado |
| --- | --- |
| ZIP de origen | `DeveloperControlCenter-win-x64-0.1.6.zip`, SHA-256 `DA5B03CF0571CE6437EFEA9EAD2310017014C875D0C82CE3C573293E08DFC769`. Manifest y versiones de archivo y ensamblados 0.1.6.0 cotejados. |
| Commit fuente | `8daf567ff523ab9ba95e4a4140679a85a9c879de`. El backend, las pruebas, las migraciones y el publicador coinciden con el commit funcional certificado `2f21213986b8f2d4deb117a68b2eabdc079e2c80`. |
| Diferencias | 0.1.5 cambió metadatos de versión. 0.1.6 añadió los estilos claros de GitHub y Despliegues y su versionado. El verificador que cambió de prefijo temporal vive en evidencia local fuera del código y del paquete. |
| Evidencia reutilizada | Build Release, npm ci, build y lint React, auditorías npm y NuGet sin vulnerabilidades reportadas y revisión focal del portable. React Doctor 82/100 con nueve advertencias existentes. La regresión 208/208 cubre GH-DEF-01, finalización atómica Job/Run, recuperación durable y reintento de persistencia sin llamadas remotas repetidas. |
| Instalación anterior | `%USERPROFILE%/Downloads/DeveloperControlCenter-win-x64-0.1.4/DeveloperControlCenter`, launcher 0.1.4.0, conservada. Los ZIP 0.1.0 a 0.1.5 también conservaron sus hashes. |
| Instalación nueva | `%USERPROFILE%/Downloads/DeveloperControlCenter-win-x64-0.1.6/DeveloperControlCenter`, launcher 0.1.6.0. |
| SQLite Personal | `%LOCALAPPDATA%/DeveloperControlCenter/personal.db`. Preflight con proceso cerrado, puerto libre y adquisición exclusiva por el verificador. |
| Respaldo | `%LOCALAPPDATA%/DeveloperControlCenter/backups/personal-before-REL-02A14D4-0.1.4-20261130-204859-5160e47810a84687bda19ffbb0d71b59.db`. Tamaño 3 506 176 bytes. SHA-256 `888C66108E85EBB8D353FB7EBE8B6551387DB21C6ECFC4EC978C838CF075D5C8`. |

El respaldo se obtuvo con SQLite Online Backup, incluyendo el contenido confirmado aunque existiera WAL. La comparación independiente en solo lectura, sin pooling, confirmó conteos y huellas lógicas equivalentes, `integrity_check=ok`, cero errores FK y 19 migraciones. La autenticación permanece en Windows Credential Manager. Se consultaron los metadatos de tres entradas DCC GitHub App y se contabilizaron dos configuraciones SQLite. No se atribuyó la entrada adicional ni se leyó su contenido.

## Línea base y primer arranque

| Grupo | Línea base |
| --- | --- |
| Catálogo GitHub | 279 repositorios, cinco monitorizados, cero stale, cero duplicados. |
| Elementos GitHub | 5 413 en total. 900 ramas, 2 178 commits, 547 PR, 23 reviews, 28 Commit Status, 847 Check Runs y 890 Workflow Runs. |
| Historial | Cinco trabajos, cinco ejecuciones y 130 resultados por operación. Cero trabajos activos y cero runs en curso. |
| Relaciones locales | Cero proyectos, repositorios de inventario, intentos de despliegue o scripts SQL. Cero vínculos proyecto–repositorio GitHub. |

El primer arranque utilizó el perfil Personal en Production. PID 39180 atendió exclusivamente en `127.0.0.1:5191`. Health, React, JS/CSS, dashboard, proyectos, catálogo, estado de conexión, historial y diagnóstico respondieron HTTP 200. La API mostró dos instalaciones, con 1 y 278 repositorios en sus respectivos catálogos, cinco monitorizados y cero stale. La lectura del historial confirmó cinco ejecuciones en caché. Los estados de sincronización reportaron ejecución inactiva.

La instancia quedó abierta para la revisión visual. Se espera el primer **Exit** para comprobar la liberación del lock, comparar SQLite con el respaldo, reiniciar y repetir la auditoría tras el cierre final. Los resultados del primer arranque están en `.artifacts/rel-02a-14d-4/`.

## Rollback

Cerrar 0.1.6 mediante **Exit** y comprobar la liberación del puerto y el lock. Preservar la base actual y el respaldo validado. Una reversión debe verificar el esquema y la compatibilidad de datos con 0.1.4. Si se requiere recuperar datos, validar el SHA-256 y la integridad de una copia independiente del respaldo antes de abrirla. Restaurar sobre la base Personal requiere autorización específica.

## Dictámenes

- **Actualización Personal 0.1.6: PARCIAL.** Instalación y primer arranque aprobados. Pendientes la confirmación visual, el cierre y la comprobación de persistencia tras reinicio.
- **Discovery real: no ejecutado**, conforme a la autorización. Queda pendiente cotejar solicitudes de autenticación, paginación y reintentos con el contador agregado y el detalle de operaciones en el binario instalado.
- **Certificación corporativa GitHub: PARCIAL.** Permisos efectivos, Commit Status real en el alcance autorizado y rendimiento global equivalente siguen pendientes. Las 28 filas de Commit Status de la base global son evidencia de caché y su conteo por sí solo no identifica el alcance corporativo.
