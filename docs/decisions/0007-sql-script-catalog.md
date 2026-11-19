# ADR-0007: Catálogo local de scripts SQL

- **Estado:** Aceptado
- **Fecha:** 2026-11-19
- **Contexto:** DCC necesita rastrear revisiones y declaraciones de scripts de release sin conectarse a bases de datos ni ejecutar SQL.

## Decisión

- Guardar únicamente identidad, metadatos, ruta relativa y SHA-256 de los bytes originales. No almacenar cuerpos SQL.
- Limitar el descubrimiento a repositorios y roots locales inventariados/autorizados. Rechazar rutas externas, UNC, traversal, symlinks y junctions; no ejecutar archivos.
- Una release incluye una única revisión por identidad lógica. Dependencias forman un DAG, tienen orden explícito y apuntan a inclusiones de esa release. Solo el éxito declarado de la revisión exacta satisface una dependencia.
- `Skipped` requiere justificación y no satisface dependencias. `NotApplicable` es distinto y tampoco representa ejecución.
- Persistir eventos, evidencias y revisiones como historia append-only. Cada intento y evento tiene secuencia local determinista; guardar separado el instante declarado del capturado.
- Requerir claves de idempotencia protegidas por unicidad en SQLite y transacciones; un payload distinto para la misma clave devuelve 409.
- Permitir evidencia histórica después de cerrar la release, sin reabrir su composición.
- Tratar cada estado como declaración local; INC-06 no autentica ni verifica un servidor remoto.

## Consecuencias

El historial sobrevive a modificaciones o desapariciones de archivos, pero el sistema no puede reconstruir contenido antiguo a partir del hash. Las proyecciones explicitan incertidumbre y no afirman qué versión corre en un ambiente. No existe conexión a SQL Server, ejecución, automatización ni almacenamiento de credenciales.

## Alternativas descartadas

- Copiar el SQL a SQLite: aumenta exposición y duplicación de secretos/datos sensibles.
- Ejecutar scripts o consultar esquemas remotos: fuera del alcance local y requiere permisos/credenciales con efectos externos.
- Inferir orden desde nombre/ruta: no garantiza dependencias correctas.
- Reescribir eventos previos ante correcciones: destruye trazabilidad.
