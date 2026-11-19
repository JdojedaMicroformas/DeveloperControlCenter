# Checkpoint — STAB-01 diseño de runtime Windows

- Rama: `feature/STAB-01-windows-startup`, creada desde `develop` (`9226fde`).
- INC-07 está integrado en develop. `main` sigue en `b14f3a9`; no se configuraron remotos.
- Resultado de esta sesión: auditoría sin modificación de código y propuesta de diseño documentada en `docs/architecture/stab-01-windows-runtime-design.md`.
- Estado: diseño pendiente de aprobación; STAB-02 no iniciado.
- Observaciones clave: API Development usa localhost:5191 y Vite 127.0.0.1:5173; la API no sirve `dist`; Production selecciona Personal y aplica migraciones al arrancar; no hay backup automático, creación explícita del directorio Personal, lock de instancia ni launcher.
- Persistencia identificada: Personal `%LOCALAPPDATA%\DeveloperControlCenter\personal.db`; Development `src\DeveloperControlCenter.Api\developer-control-center.db` bajo content root; Testing `%TEMP%\<prefix>-<guid>\*.db` temporal. No se abrieron ni migraron bases persistentes.
- Secretos: Jira token y GitHub App PEM usan Windows Credential Manager; no se consultaron entradas reales ni se mostraron secretos.
- Validación de herramientas: .NET SDK 10.0.402 y runtimes 10.0.13/10.0.15 disponibles; Node 24.22.1/npm 11.7.0. `dotnet --info` reportó acceso denegado al consultar Service Control Manager, aunque imprimió SDK/runtime instalados.
- No se ejecutaron pruebas, publish, comandos EF ni llamadas externas durante la auditoría.
- Próximo paso: revisar y aprobar expresamente el diseño antes de implementar STAB-02.
