# Guía de uso — Developer Control Center (DCC)

**Developer Control Center** es tu centro de control local para organizar proyectos, repositorios Git, sesiones de trabajo con Codex, tareas de Jira, actividad de GitHub, despliegues, scripts SQL y alertas — todo desde una sola aplicación Windows **100% local**.

---

## 1. Arranque y cierre seguro

- **Abrir DCC:** ejecuta `DeveloperControlCenter.Launcher.exe` desde tu carpeta más reciente (por ejemplo `Downloads\DeveloperControlCenter-win-x64-0.1.11\DeveloperControlCenter`).
- **Acceso web local:** DCC inicia su servidor exclusivamente en `http://127.0.0.1:5191` y abre tu navegador automáticamente.
- **Icono en la bandeja del sistema (System Tray):**
  - Permite volver a abrir la interfaz si cerraste la pestaña del navegador.
  - Usa siempre **Salir (Exit)** desde la bandeja para detener el servidor y liberar SQLite de forma limpia.
- **Dónde viven tus datos:**
  - Base de datos Personal: `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`
  - Logs de arranque: `%LOCALAPPDATA%\DeveloperControlCenter\logs\launcher-startup.jsonl`
  - Secretos (tokens de Jira y clave PEM de GitHub App): **Windows Credential Manager** (nunca se guardan en SQLite ni se devuelven al navegador).

---

## 2. Controles globales y atajos

| Control / Atajo | Qué hace |
|---|---|
| **`Ctrl + K`** (o botón *Ir rápido…* en la barra superior) | Abre el **Command Palette**: salta a cualquier pantalla, alterna tema/idioma o busca proyectos, repositorios, sesiones abiertas y alertas activas. Usa `↑`/`↓`, `Enter` y `Esc`. |
| **Botón de barra lateral** (arriba a la izquierda) | Contrae o expande el sidebar para ganar espacio en pantalla. |
| **Botón Luna / Sol** (arriba a la derecha) | Alterna entre **Modo claro** y **Modo oscuro** (guardado automáticamente). |
| **Selector de idioma** | Cambia la interfaz entre **Español** e **English** en vivo. |
| **Badge en Alertas** | Muestra el total de alertas activas (en rojo si hay críticas, en ámbar si no). |

---

## 3. Flujo recomendado (paso a paso)

### Paso 1: Inventario local (`Projects & repositories`)
Es la base de todo lo demás: primero registra tus proyectos y escanea tus carpetas locales.

1. Haz clic en **＋ Proyecto** para crear un proyecto lógico (ej. *Portal de Pagos*).
2. Haz clic en **＋ Agregar carpeta de escaneo**, escribe la ruta local (ej. `C:\Desarrollo`) y pulsa **Guardar y escanear**.
   - DCC solo ejecuta comandos Git locales de **solo lectura** (no hace fetch/pull/push ni ejecuta scripts).
3. En la tabla de **Repositorios**:
   - Asigna cada repositorio a su proyecto desde el selector de la columna **PROJECT**.
   - Usa los filtros por texto, proyecto, tecnología o estado (`Clean`, `Changes`, `Moved / missing`).
   - Usa **Copiar** junto a la rama, **Copiar ruta** o **Abrir** para abrir la carpeta en el Explorador de Windows.

---

### Paso 2: Memoria de trabajo (`Codex sessions`)
Ideal para no perder contexto entre sesiones, días o cambios de rama.

1. Haz clic en **＋ Nueva sesión**, elige proyecto, título y marca los repositorios involucrados.
2. Selecciona la sesión en la columna izquierda para ver su historial.
3. Para guardar avances, baja al formulario **Guardar checkpoint**:
   - Puedes usar las **Plantillas rápidas** (*Cierre de día*, *Antes de refactor*, *Investigación*) para rellenar la estructura Markdown en un clic.
   - Usa checkboxes (`- [x]`, `- [ ]`), encabezados y bloques de código (` ``` `). El Markdown se renderiza de forma segura sin HTML activo y los bloques de código incluyen botón **Copiar**.
   - Registra **Decisiones** (`título: detalles`, una por línea) y **Pendientes** (antepón `[blocked]` para marcar bloqueos).
   - Los checkpoints son **inmutables**; si necesitas corregir uno, usa **Corregir checkpoint** (crea una nueva revisión append-only).
4. Haz clic en **Copiar contexto para Codex** para llevarte un resumen Markdown listo para pegar en tu siguiente sesión con Codex o IA.

---

### Paso 3: Tareas de Jira (`Jira tasks`) — *Solo lectura*
1. Haz clic en **Conectar Jira Cloud** en el encabezado.
2. Captura nombre, URL (`https://tu-sitio.atlassian.net`), modo de token, correo y API token de solo lectura (`read:jira-work`, `read:jira-user`).
3. Usa **Probar conexión** y **Sincronizar ahora** para poblar la caché local (consultable incluso sin internet).
4. Desde la columna izquierda puedes:
   - **Importar una tarea por clave** (ej. `PROJ-123`).
   - **Mapear un proyecto Jira** a un proyecto local.
5. Al seleccionar una tarea, puedes vincularla a un proyecto, repositorio o sesión de Codex local.

---

### Paso 4: Integración GitHub (`GitHub`) — *Solo lectura*
1. Haz clic en **＋ Agregar GitHub App** e ingresa Nombre, `App ID`, `Installation ID` y la clave privada PEM (la App debe tener permisos de solo lectura).
2. Selecciona tu instalación y sigue este orden:
   - **Test access** para validar credenciales.
   - **Discover repositories** para listar los repositorios autorizados.
   - Marca solo los repositorios que te interesan y pulsa **Monitorear selección**, luego **Sync monitored**.
3. En cada repositorio del catálogo puedes:
   - **Vincular local**: asociarlo a un proyecto y repositorio de tu inventario local.
   - **Ver actividad**: revisar PRs, reviews, commits, checks y workflows cacheados, además de **Confirmar** o **Descartar** sugerencias de tareas Jira (nunca se confirman solas).
4. Si algo falla o queda *stale*, usa **Diagnóstico** o **Reintentar stale**.

---

### Paso 5: Releases y despliegues (`Deployments`)
Control local de qué versión/artefacto se desplegó y verificó en cada ambiente (sin ejecutar despliegues remotos).

1. Selecciona tu **Proyecto**.
2. Pestaña **Configuración**:
   - Crea tus ambientes (`TEST`, `QA`, `UAT`, `PROD`).
   - Crea tus componentes (`Backend`, `Frontend`, `Api`, `Sql`, etc.) y vincúlalos a sus repositorios.
3. Pestaña **Releases y matriz**:
   - Crea una release en el catálogo izquierdo (nace como `Draft`).
   - En **Componentes y artefactos**, incluye los componentes con su commit SHA, versión y hash SHA-256; puedes vincular tareas Jira y PRs de GitHub.
   - Pulsa **Activar** para habilitar el registro de despliegues.
   - En **Intentos y verificación**, registra cada intento (`Planned` → `Started` → `Succeeded` / `Failed`), agrega **evidencia** y registra el resultado de **verificación** (una versión solo figura verificada si fue exitosa, tiene evidencia y verificación aprobada con identidad coincidente). También puedes registrar **rollbacks** como intentos nuevos.
   - En **Matriz e historial**, consulta de un vistazo qué versión verificada está en cada ambiente y el historial inmutable.
4. Pestaña **Comparar**: selecciona dos ambientes (ej. `QA` vs `PROD`) para detectar diferencias de versión/artefacto.

---

### Paso 6: Catálogo de cambios SQL (`SQL scripts`)
Lleva trazabilidad exacta por huella **SHA-256** sin almacenar el contenido SQL ni conectarse a SQL Server.

1. Selecciona tu **Proyecto** y haz clic en **＋ Registrar un script** (elige repositorio inventariado y ruta relativa `.sql`).
2. Pestaña **Catálogo de scripts**:
   - Selecciona un script y pulsa **Escanear origen** cuando el archivo cambie para registrar una nueva revisión inmutable por hash.
3. Pestaña **Release y ejecución**:
   - Selecciona una **Release** y un **Ambiente**.
   - Incluye la revisión exacta del script con su orden y dependencias (validadas como DAG sin ciclos).
   - Registra declaraciones locales (`Planned`, `Started`, `Succeeded`, `Failed`, `Skipped` —con justificación obligatoria— o `NotApplicable`) y anexa evidencia textual.

---

### Paso 7: Panel principal y Alertas (`Dashboard` y `Alerts`)
Consolida todas las señales de la caché local sin hacer llamadas externas automáticas.

- **Vista general (`Dashboard`):**
  - Las **tarjetas KPI** (*Alertas activas*, *Críticas*, *PRs abiertos*, *Despliegues pendientes*) son clicables y te llevan directo al módulo correspondiente.
  - Selecciona cualquier proyecto para ver sus **tarjetas 360°** (también clicables) y el **anillo de cobertura de fuentes** (*Data freshness*).
  - Pulsa **Evaluar datos locales** cuando quieras recalcular alertas con la caché actual.
- **Bandeja de alertas (`Alert inbox`):**
  - Selecciona un episodio para ver su línea de tiempo y actuar mediante modales: **Reconocer**, **Suprimir** (con motivo y expiración opcional) o **Resolver**.
- **Reglas (`Rules`):** activa/desactiva reglas y ajusta severidad o umbrales en minutos.
- **Políticas de despliegue (`Rollout policies`):** declara fecha objetivo, componentes requeridos y, si deseas, igualdad obligatoria entre dos ambientes.

---

## 4. Buenas prácticas de mantenimiento

- **Antes de actualizar a una nueva versión portable:** cierra DCC desde la bandeja del sistema (**Salir**).
- **No abras `personal.db` con versiones viejas** (como `0.1.2`): tu base actual usa 19 migraciones; DCC bloqueará versiones incompatibles para proteger tus datos.
- **No borres archivos `-wal`, `-shm` ni backups** manualmente mientras la aplicación esté abierta.
- **Respaldo:** conserva la carpeta `%LOCALAPPDATA%\DeveloperControlCenter\backups` o crea un backup consistente cuando DCC esté cerrado.
