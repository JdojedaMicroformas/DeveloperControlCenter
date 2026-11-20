# STAB-02B.5 — Certificación final de cierre y persistencia

**Resultado:** PARCIAL; STAB-02B permanece abierto.
**Fecha:** 20/11/2026.
**Rama:** `feature/STAB-01-windows-startup`.
**Commit de entrada:** `f834e38`.
**main/develop:** sin cambios.
**Remotos:** ninguno.

## Fase 1 — Cierre de la instancia inicial

El usuario confirmó manualmente que eligió **Salir** en la bandeja, y que el icono desapareció. Esta observación es manual del usuario; no fue certificada mediante Computer Use.

Después de esa confirmación, las comprobaciones locales dieron:

- PID `12296`: ausente.
- Listener `127.0.0.1:5191`: ausente; `netstat -ano` no mostró entradas para el puerto.
- El registro `launcher-startup.jsonl` terminó con `shutdown-complete`, `hostStarted=false`, `hostReady=false`, `listenerAddresses=[]` y `sqliteLockHeld=false`.
- Se adquirió y liberó correctamente el archivo de exclusión correspondiente a la ruta SQLite existente usando `FileShare.None`; no se borró ni recreó el archivo de lock.

Base temporal conservada y verificada: `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/personal.db`. La ruta Personal predeterminada no se consultó.

## Fase 2 — Validaciones

| Validación | Resultado |
|---|---|
| `dotnet build DeveloperControlCenter.sln -c Release --no-restore` | Aprobado; 0 advertencias, 0 errores. |
| `dotnet test DeveloperControlCenter.sln -c Release --no-build` | Aprobado; 142/142, 0 fallos, 0 omitidas: 41 unitarias, 98 integración, 3 launcher. |
| `npm run build` | Aprobado; TypeScript y Vite compilaron. |
| `npm run lint` | Aprobado. |
| `dotnet ef migrations has-pending-model-changes ... --no-build` | Aprobado; no hay cambios de modelo pendientes. EF Tools 10.0.9 advierte que el runtime es 10.0.13. |
| `git diff --check` | Aprobado. |
| React Doctor / conectividad | Pendiente: `npm ping --fetch-retries=0 --fetch-timeout=5000` falló con `ENOTFOUND registry.npmjs.org`. No se alteraron dependencias. |

Nota: inicialmente se invocó el comando EF desde `src/frontend`, donde no pudo leer metadatos del proyecto. Se repitió desde la raíz con rutas explícitas y `--no-build`; esa ejecución final sí terminó correctamente.

## Estado de SQLite antes de la reapertura

Lectura SQLite de solo lectura sobre la base temporal, después de las pruebas:

- `integrity_check`: `ok`.
- `foreign_key_check`: 0 errores.
- Historial EF: 14 migraciones, incluyendo `20261120120000_AlertHistoryAppendOnly`.
- Proyecto sintético `STAB-02B.4 Certification`: una fila, ID `2A169DD6-5AA1-497B-AF52-C98348DE0DAA`.
- La consulta usó modo SQLite `read-only` y `query_only=ON`.

## Fases 3 y 4 — Reapertura y cierre final

**No certificadas.** Se creó un directorio de publicación nuevo bajo `.artifacts`, sin reutilizar una publicación anterior. La publicación autocontenida `win-x64` no pudo completarse: la restauración específica para `win-x64` terminó con código 1 después de “Determinando los proyectos que se van a restaurar”, sin producir un diagnóstico accionable. Los intentos de `publish --no-restore` tampoco completaron; MSBuild terminó con “ERROR al compilar” y cero advertencias/errores. El registro de diagnóstico está en `.artifacts/stab02b5-publish-diagnostic.txt`.

No se inició un EXE viejo como sustituto de la publicación limpia. En consecuencia, no se verificaron con la misma base el host reabierto, `/health`, React, el ID del proyecto después del reinicio ni un cierre final desde la bandeja. El directorio temporal y la base previa se conservaron. La integridad indicada arriba acredita el estado posterior a las validaciones, no una persistencia tras reiniciar el launcher.

## Evidencias

- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-startup.jsonl`: evento final `shutdown-complete`.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/interactive-run.txt`: ruta explícita de la base configurada al iniciar la instancia original.
- `.artifacts/stab-02b5-publish-diagnostic.txt`: diagnóstico del intento de publicación limpia.
- `.artifacts/stab-02b4-db-snapshot.py`: consulta SQLite de integridad, migraciones y proyectos en modo solo lectura.

## Clasificación

**STAB-02B.5: PARCIAL.** El cierre inicial confirmado por el usuario liberó proceso, puerto y lock; toda la suite solicitada pasó y los datos existentes permanecen íntegros. Falta la reapertura con publicación limpia y el cierre final posterior. React Doctor también queda pendiente por DNS. No avanzar a STAB-02C.
