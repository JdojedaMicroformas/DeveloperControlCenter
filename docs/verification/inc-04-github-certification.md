# Certificación real de INC-04

## Estado

**Parcialmente certificada** el 2026-11-18 mediante una GitHub App real. La instalación autorizó un repositorio, la aplicación recuperó su clave desde Windows Credential Manager, sincronizó datos y mantuvo la caché tras reiniciar. El único repositorio autorizado observado es público y no tenía PRs ni datos de CI; por ello, el acceso real a repositorios privados y los estados con registros reales permanecen pendientes. No se hizo merge.

## Preparar GitHub App

1. En GitHub, crea una GitHub App privada para la cuenta personal u organización propietaria de los repositorios.
2. En Repository permissions selecciona solo `Metadata: Read-only`, `Contents: Read-only`, `Pull requests: Read-only`, `Commit statuses: Read-only`, `Checks: Read-only` y `Actions: Read-only`.
3. No actives permisos de escritura ni suscripción a webhooks para esta integración de consulta.
4. Genera una clave privada PEM desde la configuración de la App y conserva el archivo fuera del repositorio. Instala la App seleccionando los repositorios que Developer Control Center debe leer.
5. Obtén el App ID y el Installation ID de esa instalación.

## Verificar

1. Ejecuta la API local en Windows y abre **GitHub**.
2. Agrega App ID, Installation ID, nombre y PEM. Confirma que la respuesta de la API no contiene la clave.
3. Usa **Test access**. Debe devolver la instalación conectada y el conteo de repositorios seleccionados; incluye al menos un repositorio privado permitido.
4. Ejecuta **Sync** y confirma repositorios, ramas, commits, PRs, reviews, commit statuses, Check Runs y workflow runs desde enlaces de GitHub.
5. Confirma que estados pendientes, exitosos, fallidos, PR cerrado y fusionado se muestran como datos cacheados.
6. Revisa relaciones Jira sugeridas; una clave duplicada entre instancias Jira debe permanecer ambigua hasta una elección manual.
7. Detén temporalmente la conectividad, consulta la caché y verifica que se conserva y aparece desactualizada; restablece conectividad y sincroniza otra vez.
8. Comprueba el log local por el texto PEM y por el valor del installation token: no debe aparecer. No adjuntes claves, tokens ni respuestas privadas al checkpoint.
9. Registra fecha, resultado, permisos de solo lectura y nombres no sensibles de las pruebas realizadas. No marques la certificación como aprobada si falta cualquiera de las consultas autorizadas.

La emisión del Installation access token es una petición `POST` requerida por el protocolo de GitHub App. El resto de consultas de datos deben ser `GET`; no se ejecutan workflows ni se editan PRs.

## Evidencia INC-04.1

La certificación se ejecutó sobre la base SQLite local `src/DeveloperControlCenter.Api/developer-control-center.db`, con respuestas resumidas para evitar registrar nombres privados o secretos:

- **Reinicio y credencial:** después de parar y volver a iniciar la API con la misma SQLite, `GET /api/github/installations` recuperó una instalación conectada y un repositorio. `POST .../test` volvió a Connected con un repositorio. Esto verifica que el backend pudo leer la clave protegida del usuario desde Windows Credential Manager y obtener acceso real.
- **Sincronización real:** `POST .../sync` devolvió 1 repositorio, 4 elementos y `isStale=false`. La caché contenía 1 rama y 3 commits. La respuesta del endpoint de PRs fue vacía; por eso no había reviews y no se consultó el endpoint de reviews por PR. Commit statuses y Check Runs se consultaron para los commits, y Actions workflow runs se consultó; no devolvieron filas. No se ejecutó ningún workflow.
- **Persistencia:** tras reiniciar el proceso, SQLite conservó la instalación, 1 repositorio y los 4 elementos. Una nueva prueba de acceso y sincronización terminó correctamente.
- **Offline:** una ejecución aislada simuló la caída del proxy de salida sin cambiar ajustes globales. La sincronización respondió 503, la conexión quedó Offline, y las lecturas locales devolvieron el mismo repositorio y los mismos 4 elementos marcados como desactualizados. No se borró caché.
- **Restablecimiento:** después de la prueba offline, una nueva sincronización real dejó la conexión Connected, 1 repositorio/4 elementos y cero elementos desactualizados.
- **Logs:** se revisó la salida capturada de la API. No apareció PEM, token de instalación ni credencial. El primer intento dentro del sandbox dejó una excepción de transporte que mostraba el proxy inaccesible pero no contenía credenciales; se corrigió para responder con estado offline redactado. El API local registra a consola, sin depender de permisos de escritura del Windows Event Log; los logs normales no registran headers ni cuerpos de GitHub.
- **Escrituras remotas:** el tráfico de sincronización observado se realizó como lecturas; la única petición `POST` remota de la implementación es para emitir el Installation access token. No se modificaron permisos, repositorios, PRs ni workflows.

La suite también reveló un límite de espera del harness de escaneo de inventario demasiado corto para máquinas lentas; se amplió a 60 segundos y la prueba de worktrees y la suite completa pasaron.

### Pendiente para certificación completa

1. Instalar la App en al menos un repositorio **privado** autorizado y ejecutar test/sync reales.
2. Repetir con un PR real para probar reviews; si hay Check Runs, workflow runs o commit statuses, validar estados concretos reales. La suite simulada sí cubre PR abierto/cerrado/fusionado y estados pending/success/failure, pero eso no sustituye evidencia remota.
3. Registrar la fecha y resultados sin incluir nombres del repositorio, claves, tokens ni contenido privado.
