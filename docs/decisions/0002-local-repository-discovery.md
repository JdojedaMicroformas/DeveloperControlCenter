# ADR 0002: Descubrimiento local de repositorios

- Estado: Aceptada
- Contexto: el inventario necesita leer metadatos Git y agrupar repositorios sin modificar contenido local ni permitir aperturas de rutas arbitrarias.
- Decisión: autorizar explícitamente raíces locales; explorar con profundidad y número máximo de carpetas; omitir enlaces por defecto; ejecutar solo comandos Git locales de lectura con argumentos separados y sin shell; detectar tecnologías mediante archivos declarativos; preservar registros ante escaneos inaccesibles o parciales.
- Consecuencias: la detección es segura y repetible para repositorios locales, pero trabajos en curso no sobreviven al cierre del proceso y las rutas movidas se representan como un registro anterior `Missing` más un nuevo registro en la ruta actual.
