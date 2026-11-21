# REL-02 — Propuesta de alcance: certificación de conectores

**Estado:** propuesta para revisión; no autorizada para implementación.
**Base:** REL-01 dictaminó LISTO CON RESTRICCIONES.
**Propósito:** reunir evidencia reproducible para las integraciones Jira Cloud y GitHub App.

## Objetivo

Determinar si las integraciones de solo lectura funcionan con las instancias y permisos autorizados del usuario, conservan una caché útil frente a fallos de red y no exponen credenciales. Las pruebas reales solo consultarán datos; no crearán ni modificarán recursos remotos.

## Alcance propuesto

### Jira Cloud

- Recuperar la credencial desde Windows Credential Manager mediante la conexión local configurada; no imprimirla ni transferirla a documentación.
- Probar identidad con /rest/api/3/myself.
- Consultar un proyecto y una issue permitidos por la cuenta.
- Verificar paginación con nextPageToken si la instancia devuelve más de una página.
- Evaluar una credencial inválida/revocada y permisos insuficientes con respuestas simuladas 401/403; la instancia real no se revoca para probar errores.
- Comprobar sincronización incremental y reconciliación, persistencia SQLite, asociaciones locales y consulta offline después de una lectura autorizada.

### GitHub App

- Recuperar App ID, Installation ID y clave protegida desde Windows Credential Manager sin exponer la clave ni JWT/token de instalación.
- Verificar autenticación y selección de instalación/repositorios autorizados.
- Probar un repositorio privado expresamente autorizado, si existe.
- Consultar ramas y commits; consultar un PR, reviews, commit statuses, Check Runs y Workflow Runs cuando existan datos representativos.
- Verificar paginación, límites de tasa y Retry-After cuando corresponda.
- Mantener las llamadas de datos en GET. La petición POST de protocolo necesaria para obtener el token de instalación no concede permiso para operaciones de escritura de negocio.
- Comprobar sugerencias Jira ambiguas, confirmación manual y preservación de asociaciones locales tras sincronizaciones repetidas o parciales.

### Red, credenciales y caché

- Verificar estado visible y recuperable ante desconexión, timeout, 401, 403, 429 y errores 5xx usando cliente HTTP simulado. Probar credencial expirada mediante una respuesta controlada y, si la renovación es automática para GitHub App, comprobarla sin registrar secretos.
- Confirmar que la caché previa sigue disponible, se marca desactualizada cuando corresponde y no se borra por falta de permisos o fallos.
- Verificar que reintentos son acotados, respetan Retry-After y no duplican entidades ni eliminan asociaciones manuales.
- Revisar logs de API/launcher con patrones de token, PEM, Authorization y cuerpos de respuesta; guardar únicamente el resultado redactado.

### Permisos mínimos

- Jira: documentar scopes efectivos de lectura y permisos de proyecto necesarios para las operaciones probadas.
- GitHub: revisar el permiso requerido por cada endpoint probado y usar permisos de repositorio en solo lectura. La instalación debe seleccionar únicamente repositorios autorizados.
- Si una función requiere un permiso que no está concedido, registrar “no verificado por permisos” y no interpretarlo como ausencia de datos.
- No cambiar permisos de la App durante la certificación. Cualquier aumento requeriría revisión y autorización separadas.

## Fuera de alcance

- Escrituras de negocio en Jira o GitHub, cambios de PR, creación de issues, comentarios, workflows o pushes.
- Implementar nuevos proveedores, flujos de negocio o reemplazar Credential Manager.
- Leer bases internas, formatos privados o archivos de estado de Codex.
- Guardar tokens, claves PEM, contraseñas, cookies, respuestas sensibles o datos personales en Git, SQLite de pruebas, screenshots, informes, checkpoints o logs.
- Actualizar dependencias de forma masiva o por el solo hecho de que una auditoría falle.

## Datos y aislamiento de prueba

- Ejecutar regresión automatizada con SQLite temporal exclusiva y rutas verificadas. No usar la base Personal ni aplicar migraciones a una base persistente.
- Realizar lecturas reales solo con cuentas/instalaciones autorizadas y sobre proyectos/repositorios indicados por el usuario.
- Redactar identificadores personales, nombres de repositorios/issues y textos remotos en los informes; anotar únicamente tipo de operación, fecha, estado HTTP/categoría, páginas leídas y resultado de persistencia.
- En ausencia de credenciales o datos apropiados, dejar el escenario como PENDIENTE o NO APLICABLE. No simular aprobación real.

## Pruebas propuestas

1. Unitarias: clasificación de errores, reintentos, expiración, estado de frescura, deduplicación y decisiones de asociación.
2. HTTP simulado: Jira 401/403/429/5xx y paginación; GitHub token expirado/renovación, 401/403/404/429/5xx, paginación y límites.
3. SQLite temporal: sincronización repetida, recuperación tras reinicio, offline con caché, fallo parcial, asociación manual preservada e integridad referencial.
4. Seguridad: HTTPS/hosts permitidos, redirecciones no seguidas, secretos ausentes de logs/errores y no llamadas fuera de hosts autorizados.
5. Real autorizada: Jira /myself, proyecto e issue; GitHub instalación, repositorio privado y objetos existentes (PR/review/checks), sin escribir datos remotos.
6. Regresión de la aplicación: dotnet build -c Release, dotnet test -c Release, build/lint de frontend, EF model check y git diff --check.

## Evidencia y criterios de aceptación

- Matriz por proveedor y escenario con estados: APROBADO REAL, APROBADO SIMULADO, NO APLICABLE, PENDIENTE o BLOQUEADO.
- Para cada prueba real: alcance autorizado, operación de lectura, fecha UTC, resultado sanitizado y confirmación de caché/reinicio cuando aplique.
- No se considera certificación real una respuesta simulada ni una prueba unitaria.
- Credenciales se recuperan desde Credential Manager; token/clave no aparecen en frontend después del envío, logs, informes, diffs ni archivos del repositorio.
- Fallos 401/403/429/offline no borran caché ni asociaciones manuales; rate-limit y reintentos se comportan de forma acotada.
- Regresión automatizada pasa; discrepancias se corrigen o se aceptan como límites explícitos antes de recomendar conectores para uso diario.

## Entregables propuestos

- Informe de certificación real y matriz de cobertura por Jira/GitHub.
- Evidencia HTTP y SQLite redactada, sin exportar secretos ni contenido remoto innecesario.
- Resultado actualizado de regresión de la aplicación.
- Checkpoint de continuidad conforme a AGENTS.md.
- Recomendación explícita de certificación completa, parcial o bloqueada por proveedor.

## Dependencias y autorización

Se requieren credenciales que el usuario haya configurado directamente en las pantallas locales, permisos ya concedidos y datos existentes apropiados para comprobar cada endpoint. La ausencia de cualquiera deja el escenario pendiente; no se solicitarán tokens en chat ni se modificarán permisos. Este documento define alcance propuesto únicamente. La implementación y la certificación requieren autorización explícita posterior.
