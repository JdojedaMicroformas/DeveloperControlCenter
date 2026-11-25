# ADR-0013: Catálogo y monitoreo local de repositorios GitHub

- Estado: Aceptado para REL-02A.12.
- Fecha: 2026-11-24.

## Contexto

Una instalación GitHub App puede autorizar cientos de repositorios. Test Access debe validar conectividad sin transformar esa comprobación en una sincronización masiva de actividad. DCC necesita conservar el inventario y la caché aun cuando el acceso cambie.

## Decisión

1. `GitHubRepository` conserva la identidad externa estable `(InstallationId, GitHubId)` y agrega `IsMonitored`, `IsAvailableInInstallation` y metadatos de catálogo. Los repositorios existentes se migran como disponibles, pero no monitoreados; las asociaciones e items existentes no se eliminan.
2. El descubrimiento consulta el listado de la instalación, actualiza metadatos y marca ausencias como no disponibles únicamente cuando el listado termina correctamente. No descarga actividad, no modifica `LastSuccessfulSyncAtUtc` y no borra datos. Un error conserva el último catálogo conocido.
3. La selección es una preferencia local explícita. Pausar o retirar una selección conserva asociaciones, caché e historial. Los repositorios nuevos se descubren sin activar monitoreo.
4. La API pagina y filtra el catálogo en SQLite. La sincronización de actividad tiene alcances separados: monitoreados, selección explícita y proyecto. Los alcances se limitan a 300 IDs por ejecución y guardan el modo/IDs/proyecto en el historial. Solo un Full sync mantiene el significado de última sincronización global exitosa.
5. `Project` y `Repository` locales continúan siendo entidades distintas. Una sincronización por proyecto resuelve asociaciones locales directas y las de componentes. Vincular requiere seleccionar una instalación y un repositorio del catálogo; vincular no activa monitoreo.
6. PR/CI de repositorios no monitoreados o ya no disponibles no se consideran observaciones aplicables para alertas. Desaplicar una condición permite cerrar su episodio según el motor, conservando su historial; no convierte desconocimiento remoto en éxito.
7. Todas las llamadas remotas continúan siendo de lectura. La aplicación no ajusta permisos, instala repositorios ni escribe en GitHub.

## Alternativas consideradas

- Monitorear por defecto todo lo que aparece en Test Access: descartado por costo y por hacer implícita una selección corporativa amplia.
- Borrar del catálogo los repositorios ausentes: descartado porque pérdida de visibilidad/permisos no debe destruir caché ni relaciones locales.
- Guardar una entidad de selección aparte: descartado en este paso; una preferencia booleana sobre la entidad existente mantiene una única identidad sin duplicar asociaciones.

## Consecuencias

Se requiere una migración SQLite versionada. El catálogo no devuelve la carga de items; el detalle de actividad se solicita por repositorio mediante la API existente. El sync global permanece disponible y requiere confirmación explícita en UI. La paginación/costo de endpoints GitHub, incrementalidad, cancelación fuera del request y medición de rendimiento quedan para A.13; permisos efectivos quedan para A.14.
