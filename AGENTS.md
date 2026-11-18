# Convenciones de Developer Control Center

- Mantener Domain libre de referencias a infraestructura, frameworks web y persistencia.
- Application expresa casos de uso y contratos; Infrastructure implementa adaptadores.
- API compone dependencias y expone HTTP, sin reglas de negocio en endpoints.
- Mantener los módulos de frontend independientes bajo `src/frontend/src/features`.
- Usar nullable reference types y nombres descriptivos en inglés para símbolos públicos.
- Agregar pruebas unitarias para reglas y pruebas de integración para contratos HTTP y persistencia.
- No incluir secretos, bases de datos locales, tokens ni archivos `.env` en Git.
- Registrar decisiones arquitectónicas relevantes en `docs/decisions`.
- Cada sesión Codex que cambie el repositorio debe guardar un checkpoint redactado y sin credenciales en `.checkpoints`.
