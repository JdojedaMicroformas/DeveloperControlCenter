# Checkpoint INC-06.2 — Aislamiento SQLite

- **Rama:** `feature/INC-06-sql-scripts`
- **Base al inicio:** `ced7e856e51ff48910c7089e584e44e8be447afd`
- **Estado:** implementación y certificación automatizada terminadas; symlink Windows pendiente por privilegios. Commit local pendiente al generar este checkpoint.

## Objetivo y cambios

Se separaron perfiles SQLite Personal, Development y Testing. Testing requiere ambiente/perfil coincidentes, root temporal directo con GUID, ruta absoluta dentro del root, ausencia de alias a bases persistentes y validación de reparse points. Los hosts de pruebas y contextos EF directos usan un helper común. El host ahora migra al arrancar después de resolver la configuración; la factoría EF de diseño usa `:memory:`.

Se agregó backup consistente con SQLite online backup API, verificación de integridad y referencias, documentación de rutas/respaldo, ADR-0008 e informe INC-06.2.

## Archivos principales

- `src/DeveloperControlCenter.Infrastructure/Persistence/SqliteDatabasePathResolver.cs`
- `src/DeveloperControlCenter.Infrastructure/Persistence/SqliteDatabaseBackup.cs`
- `src/DeveloperControlCenter.Api/DatabaseMigrationHostedService.cs`
- `tests/DeveloperControlCenter.IntegrationTests/TestingSqliteDatabase.cs`
- `tests/DeveloperControlCenter.IntegrationTests/SqliteIsolationTests.cs`
- `docs/verification/inc-06.2-sqlite-isolation.md`
- `docs/architecture/sqlite-safety.md`
- `docs/decisions/0008-sqlite-isolation.md`

## Validación

- Release build: correcto.
- Suite .NET: 83 aprobadas (28 unitarias, 55 integración), cero fallidas.
- Frontend build y lint: correctos.
- EF model check: no pending changes; EF Tools 10.0.9 vs runtime 10.0.13.
- `git diff --check`: correcto.
- Base Development y journals WAL/SHM: SHA-256, tamaño y fecha iguales antes/después; SQLite `integrity_check=ok`, 0 violaciones FK y 8 migraciones.
- Migración incremental de copia temporal y backup/restauración WAL: aprobados.
- Junction: aprobado.
- Symlink: no se pudo crear por permisos Windows; pendiente explícito.

## Restricciones respetadas

No se borró ni recreó base persistente, no se aplicaron migraciones a ella, no se ejecutó SQL Server, no se modificaron `main` o `develop`, y no se hizo merge.

## Próximo paso

Guardar commit local en esta rama después de revisar el diff. Mantener como pendiente la certificación de creación de symlink bajo una cuenta con permisos, aunque el guard de `ReparsePoint` esté implementado.
