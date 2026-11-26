# Distribución portable de Windows

Developer Control Center se distribuye como un ZIP para Windows x64. El paquete incluye una aplicación .NET autocontenida, React compilado y el runtime de .NET necesario. No instala servicios ni requiere Visual Studio, .NET SDK, Node.js, npm o Vite en el equipo de ejecución.

## Requisitos

- Windows 10/11 x64.
- Una cuenta de usuario de Windows con permiso de escritura en `%LOCALAPPDATA%`.
- Un navegador predeterminado.
- Puerto local `127.0.0.1:5191` disponible.

El equipo de compilación sí requiere .NET SDK 10, Node.js/npm y dependencias de frontend restauradas según `package-lock.json`.

## Crear una distribución

Desde la raíz del repositorio:

```powershell
.\scripts\Publish-PortableWindows.ps1 -Version 0.1.4
```

El script compila React en Production, restaura los paquetes del launcher para `win-x64`, publica Release autocontenido, genera el README y manifiesto del paquete, comprueba los archivos/activos y crea:

```text
.artifacts/distribution/DeveloperControlCenter-win-x64-0.1.4.zip
```

Al final imprime el SHA-256 del ZIP. Si ya existe un ZIP con esa versión, el script falla para evitar sobrescribirlo. Para compilar sin restaurar de nuevo npm en una máquina sin conectividad, usa `-SkipNpmCi`; ese modo requiere que `src/frontend/node_modules` ya contenga las dependencias compatibles con el lockfile.

Para un snapshot de código que no tenga `.git` (por ejemplo, uno creado con `git archive`), proporciona el SHA exacto de la revisión fuente con `-SourceCommit` y la rama con `-SourceBranch`. En un checkout normal se pueden omitir ambos parámetros y el manifiesto registra el `HEAD` y la rama actual.

El paquete contiene una carpeta raíz `DeveloperControlCenter/`, el launcher, las dependencias runtime de Windows, `appsettings.json`, `appsettings.Production.json`, `wwwroot/`, `README.md` y `build-info.json`. `appsettings.Development.json` se excluye de la distribución. El empaquetador elimina PDB y rechaza bases SQLite, sidecars, logs, archivos de entorno y archivos comunes de claves/secretos.

## Primera ejecución

1. Calcula o consulta el SHA-256 antes de distribuir el ZIP.
2. Extrae el archivo completo a una carpeta de usuario, por ejemplo `C:\Tools\DeveloperControlCenter\0.1.4`. No ejecutes el launcher desde dentro del ZIP.
3. Inicia `DeveloperControlCenter.Launcher.exe`.
4. Confirma que el navegador abre `http://127.0.0.1:5191/` y que la interfaz carga.
5. Usa el icono de bandeja para volver a abrir DCC o elegir **Salir**.

El runtime crea la base Personal en:

```text
%LOCALAPPDATA%\DeveloperControlCenter\personal.db
```

La base nunca se almacena dentro del ZIP ni junto al ejecutable. Los logs locales del launcher están en `%LOCALAPPDATA%\DeveloperControlCenter\logs`. No distribuyas esos logs como parte del paquete.

La primera ejecución puede crear la base y aplicar migraciones con el mecanismo de respaldo/staging de la aplicación. Si una migración de una base existente no puede protegerse, DCC detiene el arranque y conserva los datos y respaldos para revisión manual.

### Actualización 0.1.2 a 0.1.3

La versión 0.1.2 usa 14 migraciones y 0.1.3 usa 19. Antes de iniciar 0.1.3, cierra DCC y crea un backup consistente con el mecanismo SQLite, incluyendo transacciones confirmadas en WAL. Valida `integrity_check`, `foreign_key_check`, historial de migraciones y conteos relevantes. Conserva el backup sin modificar.

Extrae 0.1.3 en una carpeta nueva y conserva la carpeta 0.1.2. La ruta de Personal y el identificador `DeveloperControlCenter:GitHubApp:{installationId}` de Windows Credential Manager no cambian. Los datos GitHub de repositorios existentes conservan su identidad; el monitoreo persistente de repositorios recién descubiertos determina qué repositorios entran en la sincronización normal.

Después de que 0.1.3 migre la base a 19 migraciones, no abras esa misma base con 0.1.2. Para revertir, cierra DCC y ejecuta 0.1.2 con un backup compatible creado antes de la migración, restaurado deliberadamente a una ruta nueva/configuración compatible. Conserva la base migrada y el backup original; no se restaura ni se borra nada automáticamente.

### Actualización 0.1.3 a 0.1.4

La versión 0.1.4 conserva las 19 migraciones de 0.1.3 e incorpora una corrección a la promoción segura del esquema SQLite. Cierra DCC y valida un backup consistente antes de actualizar. Extrae 0.1.4 en una carpeta nueva; la ruta de Personal, la configuración local y los identificadores de Credential Manager permanecen iguales. La base de 19 migraciones puede volver a ser abierta por 0.1.3 si necesitas rollback del binario; conserva el backup y la carpeta 0.1.4 hasta verificar la recuperación. No se restaura ninguna base automáticamente.

## Actualización manual

1. Elige **Salir** en la bandeja de DCC.
2. Confirma que `DeveloperControlCenter.Launcher.exe` ya no esté activo y que `127.0.0.1:5191` esté libre.
3. Conserva `%LOCALAPPDATA%\DeveloperControlCenter` intacto. Haz y valida un respaldo consistente de SQLite antes de una actualización importante.
4. Extrae el nuevo ZIP en una carpeta distinta; no extraigas encima de la versión anterior.
5. Inicia la nueva versión y valida `/health`, la interfaz y los datos esperados.
6. Conserva la carpeta anterior como alternativa de recuperación hasta verificar el funcionamiento.

No borres, copies sobre la base activa ni restaures una base automáticamente. Si debes restaurar, detén completamente DCC, valida el backup y restaura a un archivo nuevo antes de cambiar deliberadamente la configuración local.

## Diagnóstico de fallos

- **No abre:** consulta el mensaje mostrado y el log local del launcher. Los mensajes omiten secretos y cadenas de conexión.
- **Puerto ocupado:** cierra la instancia DCC legítima o identifica el proceso dueño. No finalices procesos desconocidos.
- **Base bloqueada:** comprueba que no haya otra instancia usando la misma base. No elimines el archivo `.dcc-*.lock`; el lock activo es un handle exclusivo.
- **Falla una migración:** conserva el backup y los archivos de SQLite. No borres `-wal` ni `-shm`, no copies solo el `.db` mientras esté abierto y no restaures encima automáticamente.
- **La página no carga:** verifica que `wwwroot/index.html` y `wwwroot/assets` estén junto al ejecutable dentro de la extracción completa. No hace falta ejecutar Vite.
- **El launcher no inicia tras extraer:** extrae otra vez el ZIP completo a una carpeta normal local; no ejecutes archivos desde el visor de ZIP ni desde una unidad temporal de red.

## Límites

- No contiene MSI/MSIX ni integra el producto con Windows Installer.
- No actualiza automáticamente desde Internet.
- La versión portable opera localmente y escucha solo en loopback.
- El ZIP no incluye datos, secretos, tokens, claves privadas, perfiles de conexión ni credenciales.
