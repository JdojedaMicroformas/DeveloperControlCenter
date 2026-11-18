# ADR 0001: Fundación de la aplicación

- Estado: Aceptada
- Contexto: la aplicación es personal, local y Windows-first; debe poder crecer por módulos sin distribuirse como servicios separados.
- Decisión: usar un monolito modular ASP.NET Core 10, capas Domain/Application/Infrastructure/API, React + TypeScript + Vite y SQLite con EF Core.
- Consecuencias: operación local simple y límites explícitos entre lógica y adaptadores; las integraciones externas quedan fuera del alcance inicial.
