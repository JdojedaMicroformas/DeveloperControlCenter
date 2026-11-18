# Checkpoint INC-01: Inventario de proyectos y repositorios

## Objetivo

Catalogar repositorios Git locales con raíces configurables, agruparlos en proyectos y administrarlos desde la interfaz.

## Estado

Implementación completada en `feature/INC-01-inventory`, creada desde `develop` tras integrar `INC-00`.

## Decisiones

- Entidades separadas `Project` y `Repository`; raíces, límites y tecnologías normalizados.
- Recorrido acotado por profundidad y número de carpetas; enlaces omitidos salvo autorización explícita y solo dentro de raíz.
- Llamadas Git locales de lectura sin shell, con fsmonitor desactivado; tecnologías por archivos declarativos.
- Escaneo parcial/inaccesible conserva los registros previos; rutas antiguas se marcan `Missing` solo tras escaneo completo.
- Apertura por ID de repositorio catalogado dentro de raíz accesible.

## Archivos principales

- API: `src/DeveloperControlCenter.Api/InventoryEndpoints.cs`
- Descubrimiento y coordinación: `src/DeveloperControlCenter.Infrastructure/Inventory`
- Modelo y migraciones: `src/DeveloperControlCenter.Domain` y `src/DeveloperControlCenter.Infrastructure/Persistence`
- Interfaz: `src/frontend/src/features/inventory`
- Pruebas: `tests/DeveloperControlCenter.IntegrationTests`

## Próximos pasos

- INC-01 queda listo para revisión; no se inició INC-02.
- `dotnet test DeveloperControlCenter.sln`: 12 unitarias y 21 integración aprobadas.
- `npm run build`, `npm run lint` y `react-doctor`: correctos; `react-doctor` 100/100.
- SQLite creó sus tablas desde una base vacía y los registros se recuperaron al cerrar/reabrir el proveedor.
- `dotnet ef migrations has-pending-model-changes`: sin cambios pendientes.
- `npm audit` mantiene cinco avisos altos del advisory GHSA-fc5q-39xc-vjpf por `picomatch` 4.0.7 sin versión corregida.
- EF CLI global es 10.0.9 y EF Runtime/paquetes son 10.0.13; generación de migraciones funciona con aviso de diferencia.
- Los commits de este incremento están en el historial de `feature/INC-01-inventory`.

## Credenciales

No se guardan credenciales ni contenido de configuración sensible aquí.
