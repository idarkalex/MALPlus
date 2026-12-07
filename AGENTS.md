# MAL+ — Contexto Base (.NET 11 GA MAUI)

- **Targets:** `net11.0-android37.0` y `net11.0-windows10.0.19041.0` (`WindowsPackageType=None`). `Nullable` deshabilitado.
- **SDK:** `D:\Desarrollo\sdks\dotnet11-ga\dotnet.exe` (vía `global.json`). Usar `.\build_and_deploy.ps1` (Android), `.\run_windows.ps1` (Windows), o `dotnet build -clp:ErrorsOnly -nologo`.
- **Rama activa:** `main` (mapa arquitectónico completo en `docs/PROJECT_MAP.md`; inicio en pestaña configurada por `Settings.DefaultMenuTab`, con `DiscoverHomePage` para Discover).
- **Reglas detalladas por ámbito:** Ver `.agents/rules/` (`build-and-toolchain.md`, `xaml-ui.md`, `core-mvvm.md`, `windows-platform.md`).
- **Límites estrictos:**
  - No tocar `Services/Navigation/BackRouter.cs` salvo que la tarea lo exija.
  - Usar `OptionsSheet` / `OptionsSheetHost` en lugar de `DisplayAlert` / `DisplayActionSheet`.
  - En `MALPlus.Core` se compilan por defecto todos los `.cs` del proyecto (SDK default compile items).
