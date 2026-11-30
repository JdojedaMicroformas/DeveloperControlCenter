# REL-02A.14D.3 — Certificación diferencial del portable 0.1.5

Fecha de la campaña: 30 de noviembre de 2026.

## Paquete y procedencia

| Campo | Valor |
| --- | --- |
| Rama | `feature/REL-02-integrations-certification` |
| Código funcional certificado | `2f21213986b8f2d4deb117a68b2eabdc079e2c80` |
| Versionado y fuente del binario | `cbabbcc260780245f039af1eb2938d73683d0717` |
| Informe, matriz y notas de cierre | Commit documental que incorpora este informe. |
| ZIP | `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.5.zip` |
| SHA-256 | `5C01B57E8294F0CF76CDD98B4E531F2DBE132A11501F44D63ADAB3486E584E11` |
| Manifest externo | `.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.5.manifest.json` |
| Generación del manifest externo | `2026-11-30T19:35:12.9410419Z` |
| Formato | 66 078 467 bytes, 436 entradas, Release, win-x64 autocontenido |
| SDK y runtimes incluidos | SDK 10.0.402. .NET, Windows Desktop y ASP.NET Core 10.0.13. |
| Versiones verificadas | Archivo EXE y ensamblados Launcher y API 0.1.5.0. Versión informativa 0.1.5 en los metadatos de producto de los tres archivos. |
| SHA-256 preservado de 0.1.4 | `73D7240859D2F9862D8F45162C0C7F00CD258F59CF0B8B32E1499B1244E261FE` |

El paquete se generó con el publicador versionado, desde un `git archive` del commit fuente extraído a un directorio exclusivo fuera del repositorio. El diff desde el commit funcional contiene documentación y los campos de versión de `Directory.Build.props`, `package.json` y `package-lock.json`. Se conservaron el grafo de dependencias, el código funcional, las migraciones y el publicador.

## Build, auditorías e inspección

| Validación | Resultado |
| --- | --- |
| Build Release y restore win-x64 | Código de salida 0 en ambos comandos. |
| Publicación versionada | Código de salida 0. Ejecutó `npm ci`, build, lint y `dotnet publish` autocontenido. |
| npm audit | Código de salida 0. Cero vulnerabilidades en el lockfile del snapshot. |
| NuGet transitivo | Código de salida 0. Ocho proyectos, fuente oficial y cero vulnerabilidades reportadas. El grafo del launcher contiene los mismos 14 paquetes y versiones para `net10.0-windows` y `net10.0-windows/win-x64`. |
| React Doctor | Escaneo completo del snapshot con código de salida 0. Puntuación 82/100 en 18 archivos, con nueve advertencias (cuatro de mantenibilidad, cuatro de rendimiento y una de errores potenciales). Los hallazgos quedan registrados para revisión. |
| Inspección ZIP | Lectura de las 436 entradas y extracción fuera del repositorio. Se verificaron launcher, backend, runtime, SQLite nativo, configuración, HTML, JS y CSS. El listado excluye SQLite, sidecars, respaldos, claves, PDB, logs y archivos de desarrollo. La inspección de configuración de distribución quedó sin valores de credenciales. |

Los códigos y comandos están en `.artifacts/rel-02a-14d-3/build-d9876ce8186a4245bf84facce361795b/summary.json`. El mismo directorio conserva stdout, stderr y `audit-crosscheck.json`. Las versiones, entradas y rutas de assets están en `.artifacts/rel-02a-14d-3/static-summary.json`. El SHA-256 corresponde al ZIP generado, que sigue intacto después de agregar los resultados al manifest externo.

## Pruebas con paquetes reales

Los paquetes 0.1.4 y 0.1.5 se extrajeron fuera del repositorio después de comprobar sus hashes. Cada launcher recibió `Database__PersonalPath` limitado a un directorio temporal exclusivo. Los escenarios técnicos usaron el modo smoke del launcher, con HTTP desde otro proceso y registros de parada normal. La revisión de escritorio se registra por separado.

| Escenario | Estado | Evidencia |
| --- | --- | --- |
| PORT-015-01 · Instalación limpia | APROBADO | HTTP 200 en health, React, JS, CSS y proyectos. SQLite con 19 migraciones, `integrity_check=ok`, cero errores FK y cierre normal con liberación del puerto y del lock. |
| PORT-015-02 · Actualización 0.1.4 → 0.1.5 | APROBADO | SQLite Online Backup tras cerrar 0.1.4. Los 19 identificadores de migración y las huellas lógicas coinciden antes y después. Se conservaron proyecto, ambiente QA, componente, release, relación componente–release e historial de release. HTTP 200, cero duplicados y cero errores FK. |
| PORT-015-03 · Reinicio y persistencia | APROBADO | Misma base temporal, mismo ID de proyecto, sin duplicados, React y API HTTP 200. Huellas lógicas iguales y puerto y lock liberados. |
| PORT-015-04 · Reversión | APROBADO | El 0.1.4 inició contra una copia independiente del backup, respondió por HTTP y conservó datos e integridad con 19 migraciones. Se verificaron las huellas de la base abierta por 0.1.5 y el SHA-256 del backup original. |
| PORT-015-05 · Seguridad local | APROBADO | Host no autorizado HTTP 400, Origin no autorizado HTTP 403 y sin mutación de proyectos. El segundo launcher salió con código 0. El primero conservó el listener exclusivo `127.0.0.1:5191` y el lock hasta el cierre normal. |
| PORT-015-06 · Escritorio | REVISIÓN PARCIAL | El usuario observó diferencias visuales en los componentes de GitHub y Despliegues y confirmó el cierre mediante **Exit**. La instancia respondió por HTTP y terminó con código 0. El runner verificó `shutdown-complete`, puerto y lock liberados, SQLite íntegra y cero errores FK. |
| PORT-015-07 · Trazabilidad | APROBADO | `build-info.json` dentro del ZIP identifica el commit fuente. El manifest externo y el historial Git lo vinculan al commit funcional certificado. Se reutilizan 208/208 pruebas, las repeticiones focales y las comprobaciones de durabilidad de 14D.2A. |

La evidencia técnica está en `.artifacts/rel-02a-14d-3/portable-66834136cdf94f92a1189b3e27e2b41e/`. Incluye `summary.json`, logs del launcher, inventario lógico de SQLite y hashes de las tablas inspeccionadas. SHA-256 del backup sintético previo a la actualización: `21A2B33903FB946658A6CA2E42F947311067E4AC944F93E659BD7C3BCCD4D7EC`.

La evidencia de escritorio está en `.artifacts/rel-02a-14d-3/portable-388e871cf331447694104cd457ac3981/`. El PID temporal 68036 registró disponibilidad a las 19:55:00 UTC y `shutdown-complete` a las 20:00:20 UTC. Los hashes SHA-256 de JavaScript y CSS son iguales en los ZIP 0.1.4 y 0.1.5, como muestra `.artifacts/rel-02a-14d-3/assets-differential.json`. Queda pendiente identificar los componentes concretos y la referencia visual esperada. El cotejo de assets por sí solo no explica las diferencias observadas.

La instalación GitHub de la base sintética quedó vacía. El cambio diferencial verifica conservación de las tablas GitHub vacías y preservación de las relaciones e historial de despliegues poblados por la API. La evidencia de GH-DEF-01, finalización atómica Job/Run, recuperación durable y reintento exclusivo del resumen Full procede de la [regresión de 14D.2A](REL-02A.14D.2A-cancellation-durability-fix.md). El portable de Producción se mantuvo sin hooks de Testing.

## Restricciones y estado

- La actualización Personal requiere una autorización separada. La campaña usó exclusivamente datos sintéticos, sin credenciales, Jira o llamadas reales a GitHub.
- La certificación GitHub corporativa sigue parcial. Discovery real de 0.1.5 corresponde a REL-02A.14D.4. La validación visual de estados vacíos se limita a la interfaz.
- Se conserva el antecedente de latencia del benchmark de 276 repositorios. En las pruebas portable, EF Core emitió el aviso 20504 sobre consultas que cargan varias colecciones. El benchmark y la suite histórica de 208 pruebas se reutilizaron según el alcance definido.
- La regresión de cancelación SQLite quedó aprobada en 14D.2A. El titular exacto del lock del incidente original quedó sin identificar.
- Referencias verificadas al inicio de la campaña: `main` en `b14f3a92b6045910f97b573fe1188ce23437e019` y `develop` en `d4cd0e80c8c277504b87d3ccb4aa562cc6918a79`.

**Dictamen REL-02A.14D.3: PARCIAL.** La certificación técnica diferencial y el cierre desde la bandeja están aprobados. La revisión visual de GitHub y Despliegues sigue abierta antes de calificar el candidato para actualización Personal.
