# REL-01 — Auditoría de preparación para liberación

**Fecha:** 2026-11-20
**Rama de auditoría:** feature/REL-01-readiness-audit
**Base revisada:** develop en 8b2a2581d1596c6fd6daeb00c180e39887392f2b
**Dictamen:** **LISTO CON RESTRICCIONES**

## Resumen ejecutivo

DCC es utilizable como aplicación local personal: el inventario, la memoria de trabajo, el catálogo SQL, el control local de despliegues y el dashboard/alertas están conectados a la API y a SQLite. El paquete portable 0.1.1 tuvo certificación manual en Windows para HTTP, React, reinicio y conservación de datos; las consultas SQLite de solo lectura confirmaron integridad, claves foráneas y 14 migraciones. Esta sesión repitió build y suite automatizada sobre develop, sin iniciar DCC ni seleccionar la base Personal.

No recomiendo una liberación que prometa integraciones externas completas. Jira real sigue sin certificación por falta de credenciales disponibles en la certificación documentada; GitHub App se certificó parcialmente con un repositorio público, pero faltan escenarios reales privados, PR, reviews y CI. El análisis actual de npm tampoco pudo consultar avisos de seguridad porque registry.npmjs.org no resolvió por DNS. Estos límites deben comunicarse y resolverse antes de anunciar esas capacidades como certificadas.

No hay un bloqueador P0 confirmado para el uso local sin conectores. El dictamen es condicional a tratar Jira, las superficies faltantes de GitHub y el estado de npm como límites explícitos de esta primera liberación.

## Alcance y método

- Rama creada desde develop; HEAD inicial igual al commit integrado 8b2a2581d1596c6fd6daeb00c180e39887392f2b. main permaneció en b14f3a92b6045910f97b573fe1188ce23437e019. No se configuró ningún remoto.
- Se inspeccionaron AGENTS.md, README.md, arquitectura, distribución, launcher, composición de API, middleware, configuración de capas, páginas React y los informes de certificación de INC/STAB.
- Se inspeccionó el ZIP portable 0.1.1 ya existente, sin regenerarlo: SHA-256 A04D0059AEE857F0917F67142DBFC02D80BDCE1CF5D9732C1D5C90BF5C3DEDAC, 435 entradas. Están presentes DeveloperControlCenter.Launcher.exe, wwwroot/index.html, JS, appsettings.Production.json, README.md y build-info.json; la inspección encontró cero bases, sidecars, logs, claves, archivos .env o secretos conocidos. No se accedió a la base Personal ni al almacén real de credenciales.
- No se abrió el launcher ni se hicieron conexiones externas de Jira/GitHub durante esta auditoría. La evidencia manual anterior se atribuye a los informes versionados y no se presenta como repetida hoy.

## Estado de experiencia por módulo

| Área | Funcionalidad comprobada en código | Límites observados |
|---|---|---|
| Dashboard y alertas | Lee resúmenes, cobertura de caché, episodios paginados, reglas y políticas de rollout desde el API local. Permite evaluar la caché, reconocer, suprimir, resolver y reconciliar. | Depende de datos previos en caché; no sincroniza servicios al abrir. En un workspace vacío informa que todavía no hay proyectos. La UI no ofrece un asistente único de primera ejecución. |
| Inventario | Alta de proyectos y raíces, profundidad y cantidad acotadas, escaneo, cancelación, búsqueda/filtros, detalle y apertura por ID catalogado. | El usuario debe conocer una ruta local y añadir roots explícitamente. El estado del escaneo puede reportar problemas parciales; la interfaz no sustituye permisos del sistema de archivos. |
| Sesiones Codex | Crea sesiones por proyecto y varios repositorios, agrega checkpoints/versiones, decisiones, pendientes, evidencia; cierra, abandona, retoma y copia contexto. | La copia al portapapeles depende de permisos del navegador. La UI convierte decisiones/pendientes desde líneas de texto; la validación autoritativa ocurre en API. |
| Jira | Formulario de sitio/modo de token/Cloud ID/correo; test, sincronización, reconciliación, búsqueda, detalle y asociaciones locales. Token en campo password y backend Credential Manager según arquitectura. | Certificación real sigue BLOQUEADA_POR_CREDENCIALES. No hay evidencia de llamada Jira real en el informe INC-03.2. |
| GitHub | Configuración de App/instalación/clave, test de acceso, sincronización, repositorios locales/remotos, datos cacheados y asociaciones Jira sugeridas/manuales. | Certificación real parcial: un repositorio público y sincronización/reinicio/offline; sin evidencia real de repo privado, PR, reviews o CI en el informe INC-04. |
| Deployments | Ambientes/componentes/repositorios, releases, componentes/artifact identities, intentos y eventos, evidencias/verificaciones, rollback, matriz e comparación. Estados distinguen declaración y verificación. | No despliega ni observa servidores remotos; las evidencias y verificaciones manuales son declaraciones locales. No debe promocionarse como comprobación de qué está instalado realmente. |
| SQL scripts | Catálogo por repositorio inventariado, hash de bytes, revisiones exactas, dependencias, declaraciones por ambiente, evidencia e historial. | No ejecuta SQL ni verifica estado remoto. Los estados son declaraciones locales; el usuario debe mantener referencias a release/revisión correctas. |

### Navegación y errores

La navegación principal cambia una sección de React; no hay router con URL por sección, por lo que no existen enlaces profundos a vistas internas y recargar vuelve a la vista inicial. Es una limitación de usabilidad, no pérdida de datos. Las funciones muestran errores mediante regiones role=alert, pero varios módulos muestran directamente el mensaje HTTP que devuelve la API; antes de ampliar uso conviene normalizar mensajes para el usuario y conservar detalle técnico solo en logs redactados. El CSS principal incluye reglas responsive; esta auditoría no repitió una inspección visual de cada viewport.

## Primera ejecución y operación

La guía portable documenta extracción fuera del ZIP, inicio del launcher, navegación por bandeja y datos bajo LocalAppData. Los informes STAB-02B.4/02B.5 y STAB-02C registran pruebas manuales del launcher y de la bandeja; el informe STAB-02C documenta la primera inicialización con SQLite temporal, HTTP, React, persistencia después de cerrar/reabrir e integridad. El flujo de inventario proporciona el paso siguiente para crear un proyecto y escanear una carpeta.

No existe un wizard integrado que reúna selección de carpeta, Jira, GitHub y conectividad. Jira y GitHub sí tienen configuración y pruebas separadas en sus pantallas; cada conector es opcional y puede permanecer offline usando caché. No se afirma una prueba nueva de primera ejecución en esta auditoría para evitar abrir el perfil Personal predeterminado.

Configuración versionada de Production selecciona Personal sin fijar la ruta del equipo. La ruta Personal se resuelve bajo LocalAppData; Development y Testing tienen perfiles separados. Testing exige ruta temporal absoluta exclusiva. El host toma lock por ruta, enlaza el puerto antes de migrar, detecta incompatibilidad de esquema y, para una base existente con migraciones pendientes, usa backup online y staging; un error o promoción no segura detiene el inicio, sin restauración automática. El procedimiento de actualización mantiene datos en LocalAppData, extrae la nueva versión en otra carpeta y conserva la versión anterior como alternativa.

El launcher enlaza únicamente 127.0.0.1:5191; el middleware restringe Host y Origin, CORS no está abierto, y la coordinación usa mutex/tubería local autenticada por identidad de usuario. El segundo launcher no debe iniciar un host ni migrar si no puede verificar la instancia. Kestrel debe enlazar antes de que el servicio aplique migraciones. Hay cierre con StopAsync y liberación de lock; las pruebas automatizadas y certificaciones manuales cubren los escenarios de puerto, instancia y cierre. Los diagnósticos del launcher omiten paths, mensajes de excepción, cuerpos y configuración; Jira/GitHub almacenan secretos en Credential Manager y tokens GitHub viven en memoria.

### Modelo de confianza local

La API no requiere inicio de sesión y utiliza HTTP loopback. Eso coincide con el diseño personal local, pero significa que cualquier proceso que ya se ejecute con acceso a la sesión de Windows puede intentar llamar el API local; Host/Origin protegen contra ciertos accesos desde navegador y CORS, no constituyen autenticación de usuario/proceso para clientes locales arbitrarios. No es un defecto confirmado bajo el modelo personal documentado; es un límite que debe incluirse en el modelo de amenazas antes de compartir la distribución entre usuarios o equipos.

## Distribución y dependencias

El ZIP 0.1.1 es self-contained win-x64, con React en wwwroot. El inventario actual confirma runtime DLL, launcher, static assets, settings Production, README y build-info. El empaquetador rechaza archivos de bases, sidecars, logs, secretos y entornos. La evidencia de certificación procede de una estación Windows real; no se probó en una segunda VM limpia ni se certificaron por separado todas las revisiones de Windows 10/11.

Hecho observado: el ZIP contiene también appsettings.Development.json, además de appsettings.Production.json. No contiene secretos conocidos y Production selecciona el perfil Personal. La configuración Development no es necesaria en el paquete distribuido; conviene retirarla del paquete para reducir ambigüedad de operación (REL-01-07).

### Validaciones ejecutadas en esta auditoría

| Validación | Resultado actual |
|---|---|
| dotnet build DeveloperControlCenter.sln -c Release | Aprobado; 0 advertencias y 0 errores. |
| dotnet test DeveloperControlCenter.sln -c Release --no-build | Aprobado: 142/142 (41 unitarias, 98 integración, 3 launcher), 0 omitidas. La suite usa SQLite temporal aislada; no se inició host con perfil Personal. |
| npm run build | Aprobado; TypeScript y Vite produjeron index.html y bundle JS/CSS. |
| npm run lint | Aprobado; oxlint terminó sin errores. |
| EF Core has-pending-model-changes | Aprobado; no hay cambios de modelo pendientes. Advertencia: EF Tools 10.0.9 frente al runtime 10.0.13. |
| dotnet list package --vulnerable --include-transitive | No reportó paquetes vulnerables en los proyectos y fuentes NuGet configurados. |
| npm audit --omit=dev | NO VERIFICADO: registry.npmjs.org falló con ENOTFOUND; el endpoint de advisories no estuvo accesible. No equivale a cero vulnerabilidades. |
| React Doctor actual | NO VERIFICADO en esta sesión: npx no llegó a producir resultado y se interrumpió tras esperar sin salida; la resolución DNS del registry falló en npm audit. El último resultado registrado en INC-07.1 es 92/100 con una advertencia de complejidad de AlertsDashboardPage. |
| Ejecución manual de UI/launcher en esta sesión | No repetida. Se conserva la evidencia de STAB-02B.4/02B.5 y STAB-02C, referida arriba. |

## Matriz de hallazgos

No se confirmó ningún bloqueador P0 para el uso local sin conectores.

| ID | Componente | Evidencia y estado | Impacto / prioridad | Solución propuesta | Criterio de aceptación / dependencia |
|---|---|---|---|---|---|
| REL-01-01 | Jira | docs/verification/inc-03.2-jira-certification.md dice BLOQUEADO_POR_CREDENCIALES y lista /myself, lectura real y permisos como pendientes. | No se puede afirmar compatibilidad con Jira de la cuenta del usuario. P1 si Jira forma parte del flujo diario; no bloquea el uso sin Jira. | Conectar una instancia autorizada y completar lectura real de identidad, proyecto e issue; documentar resultado redactado. | Respuestas reales esperadas, permisos mínimos y caché recuperable offline; requiere credenciales autorizadas del usuario. |
| REL-01-02 | GitHub | docs/verification/inc-04-github-certification.md registra certificación parcial contra repositorio público; privado, PR, reviews y CI reales quedan pendientes. | Flujos de revisión y CI no están certificados en condiciones del usuario. P1 para promocionar la integración; no bloquea inventario/sesiones. | Certificar una instalación con repositorio privado autorizado y PR/reviews/checks disponibles; verificar errores de permisos sin perder caché. | Evidencia GET real, paginación y caché offline sin operaciones de escritura; requiere App instalada y datos autorizados. |
| REL-01-03 | Cadena npm | npm audit --omit=dev no alcanzó registry.npmjs.org por ENOTFOUND. No hay resultado actual de advisories npm. | Estado de seguridad de dependencias JavaScript desconocido. P1 antes de una distribución pública o recomendación general; para piloto personal, restricción explícita. | Repetir npm audit y revisar advisories/licencias desde red autorizada; evaluar, no forzar, cualquier actualización. | Reporte de auditoría reproducible con lockfile sin cambios salvo revisión aprobada; requiere DNS/HTTPS al registry oficial. |
| REL-01-04 | Compatibilidad Windows | Solo hay evidencia certificada en una estación real; docs/verification/STAB-02B.4-windows-visual.md y STAB-02C-portable.md declaran que no se probó una segunda VM limpia. | Puede haber diferencias de shell, permisos o runtime no observadas en otro equipo. P1 para afirmar soporte amplio Windows 10/11; P2 para uso en la máquina certificada. | Prueba portable en VM/usuario Windows 10 y Windows 11 limpio, con usuario estándar y sin SDK/Node. | Inicio, SQLite, UI, instancia secundaria, actualización y salida pasan en cada combinación objetivo. |
| REL-01-05 | Inicio guiado | README y pantallas tienen pasos independientes; no se encontró wizard que conduzca alta de proyecto, root, conectores y validación inicial. | Mayor fricción para primer uso; el usuario debe conocer el concepto de root y qué credenciales se requieren. P2. | Añadir asistente opcional con pasos omitibles, estado local y enlaces a cada módulo; no pedir credenciales si el conector no se usa. | Persona nueva registra proyecto/root y entiende Jira/GitHub opcionales sin editar JSON ni ejecutar comandos; depende de decisión UX. |
| REL-01-06 | React / navegación | App.tsx guarda la sección en state; no hay router de URL. INC-07.1 registra React Doctor 92/100, una advertencia de complejidad en AlertsDashboardPage. La repetición actual quedó sin resultado por conectividad. | Recargas pierden la sección activa y la pantalla de alertas es compleja de mantener. P2. | Introducir rutas internas/deep links y dividir AlertsDashboardPage; repetir revisión React Doctor con conectividad. | Refresh conserva la sección, navegación de teclado/lector de pantalla verificada, sin regresiones y nueva puntuación documentada. |
| REL-01-07 | Paquete | La inspección del ZIP 0.1.1 encontró appsettings.Development.json junto con settings Production; cero secretos conocidos. | Configuración de desarrollo innecesaria puede confundir mantenimiento; no se observó efecto en perfil Production. P2. | Cambiar empaquetador a lista allowlist de archivos/configuración Production y verificar manifiesto. | ZIP contiene solo configuración de runtime necesaria y vuelve a superar inspección/ejecución portable. |
| REL-01-08 | Evidencia release | docs/verification/STAB-02C-portable.md conserva varios intentos 0.1.1; incluye intentos bloqueados por loopback y certificación manual exitosa posterior, en secciones de certificación/build fuera de orden cronológico. | La secuencia puede confundir a quien lea solo un fragmento. El informe sí contiene hash y resultados, pero el resumen de liberación debería apuntar a la ejecución aprobada. P2. | Añadir un resumen de evidencia canónica por artefacto y fecha, dejando los intentos fallidos como historia. | Una tabla identifica el hash probado, pruebas aprobadas, reintentos fallidos y causa de cada uno sin contradecir estado final. |
| REL-01-09 | Herramientas EF | Model check pasó con aviso de tools 10.0.9/runtime 10.0.13. | Menor reproducibilidad de herramientas de migración; no hay drift del modelo observado. P2. | Alinear herramienta local con versión aprobada para EF Core runtime y fijarla en manifest local versionado. | CI/local usan tool compatible y has-pending-model-changes sigue limpio. |

## Clasificación de capacidad

- **Lista para uso local con datos sintéticos o locales:** inventario, memoria de trabajo, releases/despliegues declarativos, catálogo SQL sin ejecución, dashboard/alertas desde caché, launcher y ZIP portable 0.1.1 según certificaciones citadas.
- **Lista con límites:** uso offline y recuperación; los datos cacheados no demuestran estado remoto. Las declaraciones de despliegue/SQL no son observaciones del servidor.
- **No certificada como integración real completa:** Jira y ciertos flujos GitHub. No presentar las pruebas simuladas como certificación real.
- **No verificado en esta sesión:** advisories npm, nueva ejecución React Doctor y matriz Windows limpia multi-equipo.

## Recomendación

Permitir un piloto personal local con la versión 0.1.1 ya certificada, comunicando que Jira no está certificado y que GitHub real cubre solo sincronización parcial. Antes de una liberación pública o de depender diariamente de esos conectores, completar REL-02 y REL-03, y obtener reporte npm audit en una sesión con conectividad al registry oficial. No se recomienda crear una nueva versión distribuida hasta cerrar los hallazgos P1 aplicables al público objetivo.

El siguiente incremento recomendado es **REL-02 — Certificación de conectores y auditoría de dependencias**: mantener una base aislada, certificar Jira con credenciales autorizadas, completar escenarios GitHub privados/PR/CI y repetir npm audit. El onboarding y ajustes UX quedan después, salvo que la prueba con una persona nueva confirme que impiden el primer uso.
