# REL-02 — Matriz propuesta de pruebas

**Estado:** planificación solamente; no ejecutada.
**Rama base:** feature/REL-02-integrations-certification.
**Nota:** una prueba real solo puede ejecutarse con autorización y credenciales ya configuradas por el usuario en Windows Credential Manager. No copiar secretos a evidencia.

## Jira Cloud

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| J-A01 | Recuperar conexión configurada desde Credential Manager y consultar `/myself` | Real autorizada | Conexión válida y nombre/identidad redactada; ningún token en logs o respuesta UI | Requiere credencial Jira autorizada |
| J-A02 | Credencial inválida o revocada responde 401 | Simulada; real solo si ocurre naturalmente | Error claro, sin reintentos peligrosos ni exposición de header; caché conservada | Automatizable; real pendiente |
| J-A03 | Usuario sin permiso para proyecto/issue responde 403 o alcance vacío | Simulada y real autorizada | Distinguir falta de permisos de datos inexistentes; no borrar asociaciones/caché | Automatizable; real depende de cuenta/dataset |
| J-A04 | Consultar proyectos autorizados e issue permitida | Real autorizada | Clave/estado/proyecto comparados con UI Jira, evidencia redactada | Requiere credencial y dato autorizados |
| J-A05 | Buscar varias páginas con `nextPageToken` | HTTP simulado; real si hay volumen suficiente | Todas las páginas sin duplicados, cursor final y orden consistente | Automatizable; real puede ser no aplicable |
| J-A06 | Rate limit 429 y `Retry-After` | HTTP simulado; real solo si Jira lo devuelve | Espera acotada; estado RateLimited y caché legible | Automatizable; real no inducir límite |
| J-A07 | Sin red/timeout después de una sincronización válida | HTTP simulado más reinicio SQLite | Datos previos disponibles offline y marcados desactualizados | Automatizable; real offline no requiere credencial activa |

## GitHub App

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| G-A01 | Recuperar App/Installation y clave protegida desde Credential Manager; obtener token de instalación en memoria | Real autorizada más tests unitarios | Test de acceso correcto; ningún PEM/JWT/token en logs, frontend, DB o informe | Requiere App instalada autorizada |
| G-A02 | Clave incorrecta, JWT inválido o token expirado | Unit/HTTP simulado; real solo si ocurre sin revocación deliberada | Error categorizado; renovación del token cuando aplique; secretos redactados | Automatizable; real opcional |
| G-A03 | Acceder a repositorio privado seleccionado por la instalación | Real autorizada | Repositorio visible por ID estable, sin consultar repos no autorizados | Requiere repo privado de prueba autorizado |
| G-A04 | Repositorio sin acceso devuelve 404/403; instalación sin permiso responde 403 | HTTP simulado y real autorizada si existe un caso seguro | No interpretarlo como eliminación; no borrar caché ni asociaciones | Automatizable; real depende de un repositorio de control |
| G-A05 | Ramas y commits del repositorio autorizado | Real autorizada | Branch/SHA comparados con la UI/API GitHub, contenido mínimo redactado | Requiere repositorio autorizado |
| G-A06 | Pull request abierto/cerrado/merged y reviews | Real si existen; HTTP simulado en los demás estados | Estado y reviews coherentes; ausencia de PR se registra como no aplicable | Requiere PR/reviews existentes para aprobación real |
| G-A07 | Checks, commit statuses y Workflow Runs pending/success/failure | Real si existen; HTTP simulado en los demás estados | SHA asociado al resultado; checks recientes distinguidos de históricos | Requiere CI real con resultados existentes |
| G-A08 | Paginación y rate limit 429/`Retry-After` | HTTP simulado y real si aparece | Páginas sin duplicación; retry acotado y caché disponible | Automatizable; no inducir rate limit real |

## Caché, sincronización y recuperación

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| C-A01 | Sincronización repetida con la misma respuesta | SQLite temporal y HTTP simulado | Upsert idempotente; sin duplicados; asociaciones manuales conservadas | Automatizable |
| C-A02 | Fallo parcial en una página o recurso | HTTP simulado | Retener resultados previos; registrar fuente/alcance incompleto sin falsa ausencia | Automatizable |
| C-A03 | Expiración de frescura y consulta offline | Reloj inyectable, SQLite temporal | Marcar caché vencida; permitir lectura local; no resolver alertas por pérdida de datos | Automatizable |
| C-A04 | Cerrar y reiniciar host sobre SQLite de prueba | Integración con base temporal exclusiva | Identidades y asociaciones recuperadas; integridad y FK correctas | Automatizable |
| C-A05 | Nueva reconciliación tras recuperar conectividad | HTTP simulado; real autorizada opcional | Cursor avanza solo tras persistencia; conflictos/errores no borran cache previa | Automatizable; real opcional |

## Seguridad y permisos mínimos

| ID | Escenario | Tipo | Evidencia esperada | Estado inicial |
|---|---|---|---|---|
| S-A01 | Credential Manager guarda y recupera secretos del usuario actual | Unit/integración aislada; validación manual sin exportar secreto | Se recupera la credencial tras reinicio; en evidencia solo se anota éxito/fallo | Automatizable parcialmente; prueba Windows con credencial autorizada |
| S-A02 | Inspección de logs, errores y UI después de operaciones | Automatizada con canarios sintéticos | Cero canarios de token/PEM/Authorization o cuerpos remotos | Automatizable; nunca usar el secreto real como canario |
| S-A03 | Hosts HTTPS permitidos, redirecciones y destinos | HTTP simulado | Jira/GitHub solo a hosts previstos; HTTPS requerido; redirecciones no seguidas | Automatizable |
| S-A04 | Revisar permiso por endpoint probado | Revisión documental + configuración real de App | Matriz endpoint/permiso mínimo read; permisos no concedidos se marcan no verificados | Documental automatizable parcialmente; requiere inspección autorizada |
| S-A05 | Respuestas 401/403/429 no destruyen datos | HTTP simulado y SQLite temporal | Estado legible, error claro, datos y asociaciones manuales intactos | Automatizable |
| S-A06 | Confirmar ausencia de escrituras de negocio | Revisión de tráfico HTTP simulado/real | Jira solo endpoints de lectura; GitHub solo GET de datos aparte del POST protocolario de token; sin comandos de escritura | Automatizable; real autorizada opcional |

## Reglas para declarar resultados

- **Automatizable:** pruebas unitarias, HTTP simulado, SQLite temporal, reloj controlado y análisis de logs con datos sintéticos.
- **Credencial autorizada requerida:** lectura real Jira `/myself`, proyecto e issue; GitHub App instalada, repositorio privado y recursos reales existentes.
- **Condicional a los datos:** PR, reviews, CI, workflow runs y paginación real. Si el recurso no existe, marcar NO APLICABLE; no sustituirlo por una simulación aprobada.
- **No probar mediante daño deliberado:** no revocar credenciales, cambiar permisos, crear rate limits, modificar proyectos/PR, ni realizar escrituras remotas para generar escenarios.
- Resultado por prueba: APROBADO AUTOMATIZADO, APROBADO REAL, NO APLICABLE, PENDIENTE o BLOQUEADO. Mantener separados resultados reales y simulados.
- Evidencia real: fecha UTC, proveedor, tipo de endpoint, código/categoría, páginas/resultados contados y persistencia. Redactar nombres, IDs sensibles y contenido; no guardar headers ni cuerpos completos.
