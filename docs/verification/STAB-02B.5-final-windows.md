# STAB-02B.5 — Cierre operativo y persistencia Windows

**Resultado:** PARCIAL; STAB-02B no se cierra.  
**Rama:** `feature/STAB-01-windows-startup`.  
**Commit de entrada:** `a11c8c931d93585014e960fd7ab028385cf058a4`.  
**main/develop:** sin cambios.  
**Remotos:** ninguno.

## Fase 1 — Instancia existente

La consulta de solo lectura ejecutada el 20/11/2026 a las 10:27 (hora local) confirmó:

- PID `12296` activo.
- Nombre: `DeveloperControlCenter.Launcher.exe`.
- Ruta del ejecutable coincide con la publicación limpia `C:\Users\jdojeda\AppData\Local\Temp\dcc-stab02b4-publish-clean-0fe32169c2d8470fa6e357b2bece2f29\DeveloperControlCenter.Launcher.exe`.
- Listener `127.0.0.1:5191`, propiedad del PID `12296`.
- Ruta temporal configurada al iniciar: `C:\Desarrollo\DeveloperControlCenter\.artifacts\stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5\personal.db`.
- Archivo de coordinación SQLite presente junto a esa base. El evento `ready` del log inicial había registrado `sqliteLockHeld=true`; no se intentó abrir la base ni adquirir un segundo lock.

La ruta Personal predeterminada no se consultó. El launcher sigue abierto y el directorio temporal se conserva.

## Fase 2 — Bandeja y cierre

**NO CERTIFICADO.** La interfaz de Computer Use reanudó correctamente, pero su inventario de ventanas no expone la bandeja ni la ventana Shell/Taskbar como objetivo operable. No se hizo clic en un icono que no pudiera identificarse. Se pidió al usuario seleccionar manualmente **Salir** desde el menú contextual del icono DCC y confirmar el cierre. Hasta recibir esa acción, el proceso y puerto continúan activos.

Por tanto no hay evidencia visual de las opciones Abrir DCC/Salir, del icono desapareciendo, ni de liberación del puerto y lock por el cierre de bandeja. No se usó `Stop-Process`, `taskkill` ni otro cierre forzado.

## Fase 3 — Reapertura y persistencia

**PENDIENTE.** No se cerró el launcher; no se intentó reabrirlo. En STAB-02B.4 se creó mediante la UI el proyecto sintético `STAB-02B.4 Certification`, el API lo devolvió una vez, y una lectura SQLite de solo lectura mostró `integrity_check=ok`, cero errores FK y 14 migraciones antes/después de ejecutar la segunda instancia. Esa comparación no sustituye la reapertura requerida en esta fase.

La segunda instancia previa (PID `33008`) terminó con código 0; el host primario conservó PID `12296` y puerto, y el conteo de migraciones/proyecto permaneció igual. No se repitió para evitar actividad innecesaria.

## Fase 4 — Validaciones

Se ejecutaron las validaciones que no compiten por el listener:

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore`: aprobado, cero advertencias y errores.
- `npm run build`: aprobado.
- `npm run lint`: aprobado.
- EF Core `has-pending-model-changes`: sin cambios pendientes; EF tools 10.0.9 frente a runtime 10.0.13.
- `git diff --check`: aprobado.

`dotnet test` **no se ejecutó en STAB-02B.5** porque una prueba de integración enlaza el mismo `127.0.0.1:5191` y el DCC real continúa activo. En STAB-02B.4 la ejecución completa tuvo esa colisión; las 141 pruebas restantes pasaron filtrando únicamente `ProductionLauncherHostTests`. Esta fase exige correr la suite completa con DCC cerrado, así que la validación total queda pendiente.

React Doctor no se ejecutó. El chequeo `npm ping --fetch-retries=0 --fetch-timeout=5000` volvió a fallar con `ENOTFOUND registry.npmjs.org`; no se tocaron dependencias.

## Evidencia local

- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/interactive-run.txt`: ruta y PID al inicio.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/launcher-startup.jsonl`: evento `ready` sin evento de cierre registrado.
- `.artifacts/stab-02b4-runtime-6046c42e7ad14665b49b6b31099a1cd5/second-instance.txt`: segunda instancia e integridad/migraciones anteriores.
- `.artifacts/stab-02b5-preflight.ps1`: consulta reproducible de PID/ruta/listener (solo lectura).

## Resultado

**STAB-02B: PARCIAL.** Bloqueos exactos: se requiere que el usuario elija **Salir** visualmente desde la bandeja porque esta no es un objetivo operable en la sesión CUA; después se debe confirmar liberación del puerto/lock, reabrir con la misma SQLite y comprobar el proyecto, y finalmente ejecutar la suite completa con 5191 libre. No avanzar a STAB-02C.
