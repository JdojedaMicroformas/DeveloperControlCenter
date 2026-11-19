# Checkpoint INC-07 — Dashboard y alertas

## Objetivo

Consolidar el estado local de Jira, GitHub, Codex, releases y SQL en un dashboard y alertas deterministas sin operaciones externas.

## Estado

Implementado en `feature/INC-07-alerts-dashboard`; migración `20261119203242_AlertsDashboard` versionada y sin aplicar a la base persistente. Los cambios finales de certificación se guardan en commit local; no integrado en `develop`.

## Decisiones

- ADR `docs/decisions/0009-local-alerts-dashboard.md`; contratos `docs/architecture/inc-07-alerts-dashboard.md`.
- Evaluación sobre snapshots SQLite, sin servicios remotos.
- Resultados Triggered/Cleared/Unknown/NotApplicable; Unknown nunca resuelve.
- Fingerprint estable, episodios separados, historial append-only y cursores transaccionales.
- Rollout requiere intención explícita; supresión exige motivo y no detiene evaluación.
- Sin SQL Server, despliegues, workflows, Jira/GitHub writes ni notificaciones.

## Archivos principales

- `src/DeveloperControlCenter.Domain/Alerts.cs`
- `src/DeveloperControlCenter.Application/Alerts/`
- `src/DeveloperControlCenter.Infrastructure/Alerts/`
- `src/DeveloperControlCenter.Api/AlertEndpoints.cs` y `AlertEvaluationScheduler.cs`
- `src/frontend/src/features/alerts/`
- Migración SQLite versionada bajo `src/DeveloperControlCenter.Infrastructure/Persistence/Migrations/`

## Validación final

- `dotnet build DeveloperControlCenter.sln -c Release --no-restore -m:1`: aprobado, 0 warnings y 0 errores.
- `dotnet test DeveloperControlCenter.sln -c Release --no-restore -m:1`: 102 aprobadas (41 unitarias, 61 integración), 0 fallidas.
- `npm run build`: aprobado.
- `npm run lint`: aprobado, sin avisos.
- `npx -y react-doctor@latest . --verbose --scope changed --base develop`: 100/100, sin hallazgos para archivos cambiados.
- EF `has-pending-model-changes`: sin cambios pendientes. La CLI EF 10.0.9 advierte que el runtime es 10.0.13.
- `git diff --check`: aprobado.
- Las pruebas de integración usaron SQLite temporal aislado; no se aplicaron migraciones a las bases personales/desarrollo ni se realizaron conexiones externas.
- INC-07 no certifica conexiones reales; evalúa únicamente las cachés locales.

## Próximo paso

Revisar los commits locales de INC-07 antes de cualquier integración. No integrar a `develop` ni avanzar a INC-08 sin autorización.
