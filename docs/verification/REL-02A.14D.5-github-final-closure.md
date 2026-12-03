# REL-02A.14D.5 — Validación final de GitHub corporativo

Campaña del 2 de diciembre de 2026, hora de Ciudad de México. El usuario autorizó un único Discovery en `Microformas-S-A-de-C-V`, aceptó la limitación de Commit Status y difirió la revisión de permisos efectivos.

## Línea base

DCC Personal 0.1.6.0, binarios contrastados con el ZIP SHA-256 `DA5B03CF0571CE6437EFEA9EAD2310017014C875D0C82CE3C573293E08DFC769`, fuente `8daf567ff523ab9ba95e4a4140679a85a9c879de`. El preflight confirmó cierre, puerto y lock libres. SQLite Personal en solo lectura devolvió `integrity_check=ok`, FK 0 y 19 migraciones. Se registraron dos instalaciones, 279 repositorios, 5 413 elementos, cinco monitorizados, cinco ejecuciones y cero stale, duplicados o trabajos activos o huérfanos.

El respaldo anterior conservó su integridad. Personal tenía cinco evaluaciones de alertas adicionales. Se generó un SQLite Online Backup actualizado con SHA-256 `97EED177DDB71290BD27802E820B815B3B9CDF10A09C08CD579ECFFDC46C18D9`, 3 506 176 bytes y huellas lógicas iguales a la línea base. El respaldo original se conservó.

## Discovery real — GH-DEF-01

El launcher respondió HTTP 200 en health, React y API local. La API admitió una vez el modo Discovery (HTTP 202). La instalación local fue `a70eb89c-3d5e-4a96-a680-9f8e2b504013`, instalación externa `185497211`, Job `69e492ba-c911-4f73-9de3-5ca2397633b5` y Run `f729f6fb-9bc8-4888-8bee-64fc60cf43f5`. Job y Run finalizaron `Succeeded`. El Run inició a las 18:43:37.577 y terminó a las 18:43:52.031, con duración registrada de 14 453 ms.

| Métrica | Resultado real |
| --- | --- |
| Solicitudes HTTP | **4 en Job, 4 en Run y 4 al sumar el detalle de operaciones**. |
| Autenticación | 1 emisión del token de instalación, HTTP 201. |
| Catálogo | 3 páginas GET, HTTP 200, 280 repositorios descubiertos. |
| Reintentos y errores | 0 y 0. |
| Actividad | 0 elementos procesados. Las únicas operaciones registradas fueron autenticación y catálogo. |
| Rate limit | La operación de catálogo registró `core`, límite 12 500, restantes 12 498, usados 2, reinicio a las 19:43:28 según los encabezados registrados. |
| Cambios de catálogo | Corporativa 278→280, cinco monitorizados y cero stale. La segunda instalación se mantuvo en un repositorio. |
| Fecha de sincronización global exitosa | Sin cambio en la instalación corporativa. |

Tras el primer **Exit**, el PID 74408 terminó y el verificador adquirió el lock. El cotejo SQLite con el respaldo confirmó las huellas de caché y vínculos, la identidad de los cinco monitorizados, cero stale y la fecha global exitosa sin cambio. La segunda instalación conservó las huellas de configuración, repositorios, caché y relaciones. El total pasó de 279 a 281 repositorios. Se mantuvieron los 5 413 elementos y se añadieron un Job, un Run y dos registros de diagnóstico. El programador de alertas locales añadió dos evaluaciones.

El reinicio con la misma SQLite (PID 67868) respondió HTTP 200. Las consultas locales recuperaron los mismos Job y Run en `Succeeded`, con el contador de cuatro solicitudes y las dos operaciones de diagnóstico. Se recuperaron 281 repositorios, cinco monitorizados y seis ejecuciones totales. Ambas instalaciones reportaron cero trabajos activos.

Tras el segundo **Exit**, el PID 67868 terminó, el puerto 5191 quedó libre y se readquirió el lock. La auditoría SQLite final verificó `integrity_check=ok`, FK 0, las mismas 19 migraciones, cero duplicados y cero trabajos activos o huérfanos. Las dos particiones coincidieron con el estado lógico posterior al primer cierre. El historial conservó seis Jobs, seis Runs y 132 registros de diagnóstico. El SHA-256 del respaldo siguió coincidiendo. La evidencia local está en `.artifacts/rel-02a-14d-5/`, en particular `discovery-summary.json`, `restart-persisted-discovery.json` y `restart.result.json`.

## Consolidación GH-LIVE-01 a GH-LIVE-10

| Escenario | Estado | Evidencia |
| --- | --- | --- |
| GH-LIVE-01 Autenticación | Aprobado | Test Access histórico y emisión de token exitosa en el Discovery de 0.1.6. |
| GH-LIVE-02 Discovery y GH-DEF-01 | Aprobado | 280 repositorios, Job y Run terminales. Cuatro solicitudes tanto en resumen como en detalle. |
| GH-LIVE-03 Selección persistente | Aprobado | Cinco monitorizados en los runs previos y durante Discovery. |
| GH-LIVE-04 Sincronización selectiva | Aprobado con limitación aceptada | Dos runs controlados 5/5 con 80 elementos cada uno. Commit Status dio HTTP 200 y cero registros en alcance. El usuario aceptó ese límite. La cobertura simulada pasó. Las 28 filas históricas corresponden a otro alcance. |
| GH-LIVE-05 Recuperación stale | Aprobado | Evidencia anterior 8/8, 35 solicitudes en 12,756 s. Stale quedó en cero. |
| GH-LIVE-06 Idempotencia | Aprobado | Los dos runs controlados conservaron las 80 identidades y sus huellas. El Discovery actual se admitió una vez. |
| GH-LIVE-07 Rendimiento | Aprobado para Discovery y los alcances medidos | Discovery 14,453 s y 4 solicitudes. Los runs selectivos controlados registraron 26,804 y 23,307 s y 86 solicitudes cada uno. La comparación global equivalente permanece pendiente. |
| GH-LIVE-08 Interfaz | Aprobado para la revisión efectuada | El usuario validó la revisión visual de Personal 0.1.6. HTTP 200 de interfaz y assets en esta campaña. Escenarios visuales de error inducido fuera del alcance. |
| GH-LIVE-09 Persistencia y cierre | Aprobado | Ambos Exit, reapertura e integridad final aprobados. Persistieron los identificadores, estados y contador HTTP. Cero trabajos activos o huérfanos. |
| GH-LIVE-10 Aislamiento | Aprobado | Las huellas SQLite de la segunda instalación coincidieron con el respaldo. La API local corroboró catálogo e historial conservados. |

## Permisos efectivos — GH-VAL-03

En REL-02A.14D.5A el usuario confirmó que revisó la configuración declarada de la GitHub App y la captura de los permisos concedidos a la instalación efectiva. La captura descrita identifica la aplicación Developer Control Center, el desarrollador corporativo y la URL local `http://127.0.0.1:5191/`.

| Permiso | Configurado y concedido según la confirmación del usuario |
| --- | --- |
| Actions | Read-only |
| Checks | Read-only |
| Contents (Code) | Read-only |
| Commit statuses | Read-only |
| Metadata | Read-only |
| Pull requests | Read-only |

Según la confirmación del usuario, la captura no muestra permisos de escritura concedidos. La opción **All repositories** abarca el acceso autorizado de lectura a los repositorios corporativos actuales y futuros. Los **cinco repositorios monitorizados** son la selección operativa de DCC para la sincronización en modo Monitored. La evidencia funcional de acceso sigue siendo la de las operaciones ejecutadas en las campañas anteriores.

La confirmación del usuario queda registrada en el expediente local ignorado por Git. El archivo original de la captura no se adjuntó a esta revisión.

## Consolidación y dictamen

- **GH-DEF-01.** La corrección quedó verificada con simulaciones y con el Discovery real de 0.1.6. Job, Run y detalle coincidieron en cuatro solicitudes y el resultado persistió tras reiniciar.
- **Durabilidad.** La regresión de 14D.2A aprobó 208/208 pruebas y verificó la finalización atómica Job/Run, la recuperación durable y el reintento del resumen Full sin repetir operaciones remotas. Se reutilizó esa evidencia para el backend del candidato 0.1.6.
- **Persistencia y alcance operativo.** La actualización Personal 0.1.6 y las auditorías posteriores a Discovery verificaron caché, historial, selección, aislamiento entre instalaciones y liberación de recursos.
- **Limitaciones documentadas.** Commit Status respondió HTTP 200 con cero registros reales en el alcance autorizado. El usuario aceptó el límite. La cobertura automatizada y los 28 registros históricos fuera de alcance se conservan como evidencia separada. El rendimiento se midió para Discovery, sincronización selectiva y recuperación stale. La comparación global equivalente queda sin realizar.

**GH-VAL-03: CERRADO.**

**REL-02A.14D.5A y REL-02A.14D.5: COMPLETOS. REL-02A: COMPLETO CON LIMITACIONES DOCUMENTADAS.**

**Integración GitHub corporativa certificada para uso Personal. Apto para integración a develop.** La distribución general y la certificación empresarial quedan fuera de este alcance.

## Propuesta de integración a develop

`develop` es ancestro de la rama `feature/REL-02-integrations-certification`. Tras la autorización del usuario, verificar los SHA y el árbol limpio, crear la rama de respaldo a partir del HEAD anterior de `develop` y avanzar por fast-forward al commit documental de cierre:

```powershell
git branch backup/develop-pre-rel-02a develop
git switch develop
git merge --ff-only feature/REL-02-integrations-certification
git diff --check
git status --short --branch
git rev-parse HEAD main backup/develop-pre-rel-02a
```

La rama de respaldo debe quedar en `d4cd0e80c8c277504b87d3ccb4aa562cc6918a79`, `main` en `b14f3a92b6045910f97b573fe1188ce23437e019` y `develop` en el commit documental de cierre. Si cambian las referencias o ya existe la rama de respaldo, detener el procedimiento para revisar el nuevo estado.
