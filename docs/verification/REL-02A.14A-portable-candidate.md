# REL-02A.14A — candidato portable 0.1.3

**Dictamen: BLOQUEADO.** No se generó el ZIP candidato porque no pudo completarse `npm ci` desde una copia limpia. No se usaron dependencias `node_modules` preexistentes ni se omitió la restauración.

## Línea base y procedencia

- Rama: `feature/REL-02-integrations-certification`.
- Commit fuente de preparación: `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`.
- Commit documental base: `589ebea6bea49fd26be64768c01416cb9b0155e2`.
- Commit funcional evaluado por REL-02A.13.2C: `0099f7a4bea7bb083d0dcf99a9b5d764e87c7aab`.
- `main`: `b14f3a92b6045910f97b573fe1188ce23437e019` (sin cambios).
- `develop`: `d4cd0e80c8c277504b87d3ccb4aa562cc6918a79` (sin cambios).
- Árbol limpio después del commit documental/facilitador `f180adf`.

`f180adf` contiene ajustes del empaquetador, documentación de actualización y metadata de versión del frontend. No introduce cambios funcionales de la aplicación. El empaquetador asigna `Version=0.1.3` durante `dotnet publish`; los artefactos de 0.1.2 no se sobrescribieron.

## Compatibilidad revisada

- React package metadata: `0.1.3`; el lockfile solo cambió sus dos campos de versión raíz, sin alterar dependencias.
- SQLite: 0.1.2 tiene 14 migraciones y la fuente 0.1.3 tiene 19. Se documenta backup consistente, validación y el hecho de que una base migrada no puede abrirse con 0.1.2; rollback requiere 0.1.2 y un backup previo compatible.
- Production continúa seleccionando perfil Personal sin ruta de máquina fijada.
- El launcher mantiene el binding de `127.0.0.1:5191`; el host y middleware mantienen su política local.
- Los hooks de fallos de SQLite se registran únicamente en Testing y validan el perfil aislado Testing.
- El almacén de clave GitHub conserva el prefijo `DeveloperControlCenter:GitHubApp:`.
- La selección persistente de monitoreo de repositorios continúa usando `IsMonitored`; nuevos repositorios no se presumen monitoreados.
- Las pruebas acumuladas, migraciones y evidencia certificada se reutilizan conforme al alcance, sin volver a ejecutar las 189 pruebas ni el benchmark.

## Intentos de construcción limpia

Se creó `git archive` desde `f180adf2434c05bb64c8fb2d11e6d64bb74d4fcd`, se extrajo a staging nuevo y se verificó que no contenía `node_modules` ni `.artifacts`. El empaquetador se invocó con versión 0.1.3, commit y rama explícitos, sin `-SkipNpmCi`.

1. En staging bajo `.artifacts`, `npm ci` falló con `EPERM` al crear `src/frontend/node_modules/@types`. No se atribuye a npm registry; el staging se conservó.
2. Se repitió desde un segundo staging limpio en `%TEMP%`. `npm ci` terminó con exit code 1 y `npm error Exit handler never called!`; el log indicado por npm estaba en su caché aislada del sandbox. No había paquetes en la caché: `npm cache verify` informó 0 contenidos e índice 0.
3. `npm config get registry` devolvió `https://registry.npmjs.org/`. `Resolve-DnsName registry.npmjs.org -DnsOnly` devolvió “Acceso denegado”. No se modificó proxy, DNS ni TLS global.

Como npm ci es un prerequisito, el script abortó antes de React build, restore/publish .NET y creación del paquete. La validación de sintaxis PowerShell del empaquetador y `git diff --check` sí pasaron. No se ejecutó el producto empaquetado.

## Auditoría, riesgos y límites

- NuGet: se reutiliza el resultado aprobado de REL-02A.13.2C porque el grafo .NET no cambió; no hubo restauración/publish de este candidato.
- npm audit y React Doctor: bloqueados por acceso DNS al registry, conforme a la evidencia anterior. Esto no significa cero vulnerabilidades.
- Benchmark: permanecen las medianas 20.4%–56.8% por encima de la referencia histórica, sin causa demostrada.
- Certificación real GitHub y validación visual del launcher empaquetado: siguen pendientes. La ejecución del ZIP corresponde a REL-02A.14B y no se intentó.
- No se accedió a SQLite Personal, Credential Manager, credenciales reales, ni GitHub remoto.

No existe paquete, manifiesto de distribución ni sidecar SHA-256 de 0.1.3, por lo que no hay hash o contenido que certificar. El ZIP 0.1.2 permanece intacto. No se publicaron ni modificaron `main`/`develop`.

## Próximo paso

Reintentar desde una sesión de Windows que tenga acceso autorizado a `registry.npmjs.org` y permita la restauración local. Usar una nueva copia `git archive` del commit de preparación, ejecutar npm ci y el procedimiento completo; validar build React/lint, publish Release self-contained, inspección del ZIP, manifest y SHA. Después, ejecutar REL-02A.14B por separado. No usar `-SkipNpmCi` para sustituir la certificación limpia.
