# ADR 0009: Dashboard y alertas locales

## Estado

Aceptado para INC-07.

## Contexto y decisión

El dashboard consolida exclusivamente datos ya persistidos en SQLite. `EfAlertSnapshotProvider` no recibe clientes HTTP ni invoca Git, Jira, GitHub o servidores. El evaluador es determinista y recibe la hora de evaluación. Sus resultados son `Triggered`, `Cleared`, `Unknown` y `NotApplicable`; únicamente `Cleared` y `NotApplicable` resuelven episodios.

`AlertConditionIdentity` identifica una condición por regla, proyecto, origen y ámbito. `Alert` es una ocurrencia; `AlertEvent` mantiene historial append-only. SQLite impone una ocurrencia activa/reconocida por identidad. `AlertRuleRevision` conserva cambios de configuración y `ProjectAlertRuleOverride` aplica ajustes por proyecto.

Las políticas de rollout son explícitas por release, ambiente, componentes, fecha y gracia; la igualdad de artefactos es opcional. Sin política no se infiere un despliegue pendiente. Las supresiones exigen actor y motivo, pueden expirar, y no detienen evaluación. Reconocer no resuelve. Cuando una condición reaparece tras resolverse, inicia una ocurrencia nueva.

Un coordinador serializa evaluaciones dentro del proceso. Las reconciliaciones completas resuelven condiciones ausentes solo cuando la cobertura local de su fuente está completa. Resultados y cursores se persisten en una transacción SQLite. La evaluación no ejecuta SQL, workflows ni despliegues y no envía notificaciones.

## Consecuencias

La cobertura y frescura se presentan explícitamente. Abrir el dashboard no fuerza sincronizaciones. Las señales pueden estar desactualizadas y se etiquetan con su último dato observado. No se copian descripciones completas remotas.

## Seguridad

No se guardan credenciales ni contenido íntegro de sistemas remotos. Los textos se limitan y redactan; React los presenta como texto escapado. No hay llamadas externas ni acciones remotas.
