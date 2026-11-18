# Certificación real de INC-04

## Estado

**Pendiente.** Las pruebas automatizadas usan HTTP simulado; no se han configurado credenciales ni una GitHub App autorizada en este entorno.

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
