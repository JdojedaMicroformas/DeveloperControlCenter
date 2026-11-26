# Developer Control Center 0.1.3

## Cambios incluidos

- Diagnóstico de sincronización GitHub por repositorio y operación.
- Estados de sincronización parcial y recuperación selectiva.
- Catálogo de repositorios autorizados y selección persistente para monitoreo.
- Sincronización por proyecto y motor en segundo plano con concurrencia controlada.
- Progreso visible, cancelación y durabilidad de trabajos.
- Recuperación ante terminaciones abruptas del worker y protección contra admisiones durante el apagado.
- Correcciones para cancelación tardía y preservación de caché ante escrituras canceladas.
- Migraciones SQLite del esquema 14 al 19.

## Certificación y límites

Los cambios anteriores cuentan con build y pruebas automatizadas con GitHub simulado y SQLite temporal conforme a REL-02A.13.2C. No equivalen a una certificación completa de GitHub real: el acceso y el comportamiento de la organización/repositorios reales siguen pendientes de validación por separado.

La inspección visual del launcher empaquetado también está pendiente para REL-02A.14B. La auditoría `npm audit` y React Doctor no pudieron consultar `registry.npmjs.org` por `ENOTFOUND`; no se afirma ausencia de vulnerabilidades npm. NuGet no reportó vulnerabilidades en la auditoría registrada en REL-02A.13.2C; repetirla si cambia el grafo de paquetes.

## Rendimiento

El benchmark local simulado de 276 repositorios fue funcional, pero sus medianas quedaron entre 20.4% y 56.8% por encima de la referencia histórica. No se identificó una causa y no se realizó optimización en este candidato. Estas cifras no predicen latencia ni límites de GitHub real.

## Actualización de datos

La versión 0.1.3 incorpora 19 migraciones frente a las 14 de 0.1.2. Crea y valida un backup consistente antes de actualizar. Una base ya migrada a 19 no es compatible con el binario 0.1.2. Para rollback, usa 0.1.2 junto con un backup previo compatible; consulta `PORTABLE-GUIDE.md`. La ubicación LocalAppData y el identificador de Windows Credential Manager permanecen iguales.
