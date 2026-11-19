# Certificación funcional INC-05.1

## Resultado

**INC-05: COMPLETO para el alcance local y funcional certificado** en `feature/INC-05-deployments`. La prueba funcional corrió el pipeline HTTP ASP.NET Core mediante `WebApplicationFactory` y `HttpClient`, con una SQLite temporal aislada. No usó MIC, MIC_UAT, IIS, servidores, credenciales externas ni GitHub/Jira remotos. El host se cerró y volvió a iniciar sobre la misma SQLite antes de comprobar la recuperación.

La certificación valida el registro y las declaraciones locales, no que una versión esté instalada en un servidor. “Succeeded” y la verificación manual son eventos sintéticos de la prueba.

## Escenario ejecutado

Se creó por API el proyecto `INC-05.1 Certification Project`, ambientes `UAT` y `QA`, componentes `Backend`, `Frontend` y `Worker`, y release `1.4.0`. Cada componente recibió valores de prueba independientes para SHA de origen, versión, SHA-256 e identificador de artefacto. Los valores concretos de hash/commit e IDs se omiten en este informe; eran sintéticos y la SQLite se eliminó al terminar.

- **Backend:** `Planned → Started → Succeeded`; tras `Succeeded`, la matriz dejó `LastVerifiedVersion` vacío, `IsVerificationPending=true` e `IsUncertain=true`. Se agregó evidencia textual sintética y una verificación `Manual/Approved`; la respuesta informó evidencia suficiente. Luego se creó un rollback `Planned` con nuevo ID y referencia al intento Backend original.
- **Frontend:** `Planned → Started → Failed`; la matriz mostró el intento fallido, sin éxito declarado ni versión verificada.
- **Worker:** se incluyó en la release y no se registró ningún intento; la matriz lo mostró como pendiente y sin datos de estado incierto.
- **Historial:** devolvió tres intentos: Backend original, Frontend fallido y rollback Backend. El original conservó su verificación y el rollback quedó como intento separado.
- **Reinicio:** con el host nuevo y la misma SQLite, el historial conservó los tres intentos y sus relaciones; la matriz volvió a mostrar Backend `Planned` por el rollback, Frontend `Failed` y Worker pendiente.
- **Comparación:** UAT contra QA devolvió `Incomplete` para Backend y Frontend (hay actividad en UAT, pero QA no tiene observación) y `No data` para Worker. Ninguna diferencia se clasificó como error ni se afirmó que hubiese una versión instalada remotamente.

## Requests y respuestas resumidos

Todos los requests usaron `HttpClient` local contra el API de pruebas. Los IDs se sustituyen por etiquetas y las huellas por `<hash sintético omitido>`.

| Request | Resultado comprobado |
| --- | --- |
| `POST /api/projects/` con nombre del proyecto de certificación | `201 Created`; devuelve proyecto local |
| `POST /api/deployments/environments` para UAT y QA | `200 OK`; devuelve IDs locales |
| `POST /api/deployments/components` para Backend, Frontend y Worker | `201 Created` por componente |
| `POST /api/deployments/releases` con `name=1.4.0` y clave idempotente | `201 Created`; release inicialmente `Draft` |
| `POST /api/deployments/releases/{id}/components` × 3 | `201 Created`; cada componente conserva sus cuatro identidades de artefacto |
| `PUT /api/deployments/releases/{id}/status` con `Active` | `204 No Content` |
| `POST /api/deployments/attempts` Backend y Frontend; eventos `Started`, `Succeeded`/`Failed` | `201 Created` para intentos y eventos |
| `GET /api/deployments/releases/{id}/matrix` después de Backend `Succeeded` | `200 OK`; no presenta versión verificada y marca verificación pendiente |
| `POST /api/deployments/attempts/{id}/evidence` y `/verifications` manual aprobada | `201 Created`; la verificación tiene evidencia suficiente |
| `POST /api/deployments/attempts` con `kind=Rollback` | `201 Created`; ID nuevo, `RollbackSourceDeploymentId` apunta al intento original |
| `GET /api/deployments/releases/{id}/history` | `200 OK`; tres intentos, incluido el rollback independiente |
| Tras reiniciar, `GET .../history` y `GET .../matrix` | `200 OK`; mismos intentos, eventos y estados desde SQLite |
| `GET /api/deployments/compare?leftEnvironmentId=UAT&rightEnvironmentId=QA` | `200 OK`; Backend/Frontend `Incomplete`, Worker `No data` |

## Pruebas negativas

| Caso | Resultado |
| --- | --- |
| Aprobar verificación sin evidencia | `400 Bad Request`; no se crea verificación aprobada |
| Estado de evento `DeployingNow` | `400 Bad Request` |
| Reutilizar idempotency key de evento con payload distinto | `409 Conflict`; el payload original permanece |
| Agregar componente a release cerrada | `409 Conflict` |
| Asociar repositorio inexistente a componente existente | `404 Not Found` |
| Evidencia de archivo con `../../outside.txt` | `400 Bad Request` |
| Declarar `AuthenticatedAutomation` sin proveedor/autenticación configurado | `400 Bad Request` |

## Validaciones finales

- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: aprobado, cero warnings/errores.
- `dotnet test DeveloperControlCenter.sln --no-build --no-restore -m:1`: 28 pruebas unitarias y 44 de integración aprobadas, incluyendo `DeploymentCertificationTests`.
- `npm run build`: aprobado.
- `npm run lint`: aprobado.
- React Doctor `npx -y react-doctor@latest . --verbose --scope changed`: 92/100. Se corrigieron etiquetas accesibles de ambos selectores de comparación y se mantuvieron guardas de efectos asíncronos. Persiste un aviso de mantenibilidad por complejidad de control de `DeploymentsPage`; no se suprimió ni se cambió su comportamiento durante la certificación.
- `dotnet ef migrations has-pending-model-changes --project src/DeveloperControlCenter.Infrastructure --startup-project src/DeveloperControlCenter.Api --no-build`: sin cambios pendientes. Se mantiene aviso de herramienta EF 10.0.9/runtime 10.0.13.
- `git diff --check`: aprobado; Git reportó únicamente aviso de conversión LF→CRLF para el archivo React en Windows.

## Límites

El escenario usa datos sintéticos y SQLite temporal, no una conexión a servidores. La aplicación sigue sin autenticar verificaciones de CI ni comprobar despliegues reales. Jira y GitHub se consultan solo como cachés locales y no participaron en este escenario. La certificación de INC-05 no cambia el estado pendiente documentado de las certificaciones reales Jira/GitHub.

## Evidencia reproducible

El caso automatizado está en `tests/DeveloperControlCenter.IntegrationTests/DeploymentCertificationTests.cs`. Usa la API HTTP de la aplicación, SQLite temporal compartida entre dos instancias del host y elimina la base aislada al finalizar. Sus asserts cubren las respuestas funcionales y negativas resumidas arriba; no contiene credenciales ni se conservaron datos de la base temporal.
