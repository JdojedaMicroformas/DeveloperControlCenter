# REL-01 — Plan priorizado para liberación

Este plan sigue el dictamen **LISTO CON RESTRICCIONES** de [la auditoría REL-01](REL-01-readiness-audit.md). No autoriza publicación, despliegue ni implementación automática. Cada etapa requiere revisión de resultados antes de abrir la siguiente.

## REL-02 — Certificación de conectores y dependencias

- **Objetivo:** completar evidencia Jira/GitHub real y resolver el estado desconocido de npm advisories.
- **Alcance:** Jira /myself, proyecto e issue permitidos; GitHub App con repositorio privado autorizado, PR, reviews y checks disponibles; sincronización/cache/offline; npm audit y revisión manual de advisories. Mantener operaciones remotas en solo lectura.
- **Componentes:** docs/verification, pruebas de integración existentes; configuración local de credenciales solo desde la UI y almacén Windows. No guardar secretos en el repositorio.
- **Dependencias:** credenciales Jira autorizadas; GitHub App/instalación con repositorio y datos de PR/CI; DNS/HTTPS a Jira, GitHub y registry.npmjs.org.
- **Pruebas:** fixtures HTTP/SQLite; evidencia real sanitizada; offline después de sincronizar; rate limit/401/403; npm audit con lockfile; build/test React y .NET.
- **Aceptación:** distinguir explícitamente éxito real, no aplicable y bloqueado; no hay escritura remota; reporte npm audit actual; no hay pérdida de caché/asociaciones ante error.
- **Riesgos:** datos personales de Jira; disponibilidad de PR/checks reales; advisories pueden exigir cambios incompatibles. Aprobación antes de cualquier actualización.

## REL-03 — Primera ejecución y diagnóstico guiado

- **Objetivo:** que una persona nueva configure el espacio sin editar archivos ni conocer detalles internos.
- **Alcance:** wizard opcional para crear/seleccionar proyecto, añadir root, escanear, explicar conectores opcionales y mostrar estados/acciones siguientes; mensajes claros para puerto, base bloqueada, offline y permisos.
- **Componentes:** App shell, Inventory, Jira/GitHub setup, dashboard y docs de uso.
- **Dependencias:** resultados de pruebas con una persona nueva; no depende de agregar nuevos servicios.
- **Pruebas:** base Testing temporal vacía; flujo con internet ausente; sin Jira/GitHub; credencial faltante; error de root; restauración/reinicio; accesibilidad básica.
- **Aceptación:** se inicia sesión, crea proyecto, cataloga un repositorio y entiende conectores omitibles sin editar JSON, terminal ni secretos en logs.
- **Riesgos:** no inducir al usuario a conceder scopes innecesarios; persistir solo elecciones locales y no guardar secretos en frontend después del envío.

## REL-04 — Navegación, accesibilidad y claridad operativa

- **Objetivo:** conservar la sección al recargar y simplificar pantallas complejas.
- **Alcance:** rutas internas para módulos; subcomponentes en alertas; nombres accesibles, mensajes de error orientados a acción y estados vacíos coherentes.
- **Componentes:** App.tsx, AlertsDashboardPage, CSS y utilidades API compartidas.
- **Dependencias:** REL-03 define la navegación de primer inicio.
- **Pruebas:** deep-link y refresh por sección, teclado, nombres accesibles, errores HTTP, viewports móvil/escritorio; build/lint y React Doctor.
- **Aceptación:** ninguna acción primaria sin respuesta/estado; refresh conserva módulo; diagnóstico no expone secretos; React Doctor revisado y findings aceptados o corregidos.
- **Riesgos:** React Doctor puede aportar heurísticas, no sustituye pruebas funcionales ni de accesibilidad.

## REL-05 — Paquete portable limpio y matriz Windows

- **Objetivo:** reducir ambigüedad del paquete y verificar equipos objetivo adicionales.
- **Alcance:** allowlist para configuración distribuida (excluir appsettings.Development.json); ejecutar ZIP en VM/usuario estándar Windows 10 y Windows 11 sin SDK/Node; ejercicio de actualización manual y recuperación sobre datos sintéticos.
- **Componentes:** scripts/Publish-PortableWindows.ps1, README del paquete, docs/distribution y verificación.
- **Dependencias:** acceso a VMs limpias y artefacto de candidato con SHA nuevo.
- **Pruebas:** hash, ZIP íntegro, archivos prohibidos, primera ejecución, persistencia, segundo launcher, loopback, salida, actualización en carpeta paralela; no tocar Personal real.
- **Aceptación:** mismo conjunto de pruebas pasa en cada SO objetivo; datos separados y backup conservado; ningún secret/DB en ZIP.
- **Riesgos:** SmartScreen/editor no verificado; esta etapa no introduce firma de código ni instalador. Decidir más adelante si la distribución a terceros lo exige.

## REL-06 — Resumen canónico de certificación

- **Objetivo:** aclarar la cronología de intentos de STAB-02C para futuros lectores.
- **Alcance:** añadir una tabla de ejecuciones por SHA del ZIP, hora/sesión, comprobaciones, resultado y causa; conservar los intentos bloqueados como historia.
- **Componentes:** docs/verification/STAB-02C-portable.md, README y guía portable si requieren enlaces.
- **Dependencias:** cotejar contra evidencia ya guardada; no reconstruir ni alterar artefactos certificados.
- **Pruebas:** revisión de links, hashes, historial Git y diff --check.
- **Aceptación:** hash 0.1.1 y sesión manual aprobada quedan claramente vinculados; reintentos bloqueados no se presentan como certificación aprobada ni borran la aprobación anterior.
- **Riesgos:** documentación ambigua no debe corregirse reinterpretando resultados originales.

## REL-07 — Reproducibilidad de herramientas

- **Objetivo:** alinear la herramienta EF con la versión runtime aprobada y guardar auditoría de dependencias.
- **Alcance:** fijar versión de dotnet-ef mediante herramienta local; documentar npm audit, fuentes NuGet y fecha de revisión; analizar actualizaciones propuestas individualmente.
- **Componentes:** .config/dotnet-tools.json, documentación de build/auditoría y scripts de validación.
- **Dependencias:** confirmar si herramienta local está ya versionada y disponer de red autorizada para restore/audits.
- **Pruebas:** restore, migraciones list/model check, build/test y npm ci desde copia limpia; diff --check.
- **Aceptación:** comandos de modelo usan la versión fijada compatible, lockfile reproducible, advisories consultados y cambios de paquetes evaluados.
- **Riesgos:** no actualizar versiones masivamente ni cambiar package-lock sin aprobar compatibilidad.

## Orden recomendado

1. REL-02 (bloquea afirmar conectores completos y conocer advisories npm).
2. REL-05 (antes de generar/entregar un nuevo artefacto portable).
3. REL-03 (mejorar primera ejecución para uso diario).
4. REL-04 (mejora de navegación y accesibilidad).
5. REL-06 (reconciliación documental sin tocar evidencia).
6. REL-07 (reproducibilidad de herramientas; puede adelantarse si se crearán migraciones).

El plan no avanza automáticamente. Solicitar autorización específica para el siguiente incremento.
