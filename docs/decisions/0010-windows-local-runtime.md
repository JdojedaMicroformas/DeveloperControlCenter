# ADR 0010: Runtime local Windows con launcher de bandeja

- **Estado:** Aceptado para STAB-02B.
- **Fecha:** 2026-11-19.

## Contexto

DCC necesita una experiencia local sin terminales ni Vite durante el uso, sin instalar servicios Windows y sin abrir su API a la red local. La persistencia SQLite ya requiere un lock exclusivo y migraciones protegidas.

## Decisión

Se reutiliza una composición única `ApiHost` para `Program`, launcher y TestHost. Un launcher WinForms `WinExe` mantiene la API embebida en su proceso, sirve el frontend compilado desde `wwwroot`, enlaza Kestrel solo a `127.0.0.1:5191` y ofrece icono de bandeja para abrir/cerrar. El host sigue siendo propietario del lock SQLite.

La identidad de instancia usa un mutex local por SID; el segundo launcher solo solicita abrir la URL fija mediante named pipe del usuario actual tras comprobar PID, ruta de ejecutable y desafío. No hay endpoint de apagado. Migraciones de bases existentes se ejecutan después del bind de Kestrel, sobre staging respaldado y validado por la lógica STAB-02A.

## Consecuencias

- La versión distribuida requiere un build npm previo para generar wwwroot, pero no Node/Vite al ejecutarse.
- Production no expone OpenAPI. CORS sigue desactivado y Host/Origin se validan.
- El publish x64 autocontenido puede ejecutarse sin instalar el runtime .NET.
- La certificación automatizada no sustituye una comprobación manual de bandeja/navegador en el Windows de destino.
- No hay instalador ni actualización automática en STAB-02B.
