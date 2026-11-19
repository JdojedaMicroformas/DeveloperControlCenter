# INC-07 — Dashboard y motor local de alertas

El dashboard presenta agregados por proyecto, detalle, cobertura por fuente y bandeja paginada. Abrir la página solo consulta SQLite. La evaluación manual o programada opera sobre snapshots locales sin sincronizar conectores.

## Contratos HTTP

- `GET /api/dashboard/projects` y `GET /api/dashboard/projects/{projectId}`: resumen y detalle.
- `GET /api/alerts`: filtros por proyecto, estado, severidad, regla, origen, fechas y página (máximo 100 elementos); `GET /api/alerts/{id}` incluye historial.
- `POST /api/alerts/{id}/acknowledgement`, `/suppression` y `/resolution`: anexa eventos; supresión/resolución requieren actor y motivo.
- `POST /api/alerts/evaluate?fullReconciliation={bool}` y `GET /api/alerts/evaluation/latest`.
- `GET/PUT /api/alert-rules[/{code}]`; override en `PUT /api/projects/{projectId}/alert-rules/{code}`.
- `GET/POST/PUT/DELETE /api/alert-rollout-policies` para intención de despliegue declarada.

## Reglas

Incluye Jira inactivo, PR inactivo, CI fallido, checkpoint desactualizado, release parcial, despliegue fallido/no verificado, SQL pendiente/fallido, igualdad entre ambientes solo bajo política explícita, y conector offline/caché vencida. Severidad, umbral y gracia son configurables/versionados.

`Unknown` conserva alertas. En una reconciliación completa, una condición ausente solo se resuelve cuando la cobertura de la fuente es completa; un error parcial no se interpreta como ausencia. Los umbrales temporales tienen reevaluación programada incluso sin nuevos registros. Un `Skipped` justificado se trata como no aplicable.

No se genera una alerta de rollout sin política explícita. Una política de igualdad compara solo identidades observadas de ambos ambientes. La falta de evidencia produce incertidumbre, nunca una inferencia de versión instalada.

## Operación y seguridad

La evaluación inicial, incremental cada cinco minutos y completa cada 24 horas es local. Las evaluaciones serializadas guardan cursores/resultados en una transacción. No se llaman APIs, no se ejecutan comandos, SQL, scripts, despliegues o workflows. Los textos se limitan y redactan antes de persistir; no se almacenan secretos ni descripciones remotas completas.
