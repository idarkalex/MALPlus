---
trigger: model_decision
description: Read before building, compiling, deploying, or running MAL+ on Android or Windows.
---

# MAL+ Build & Toolchain

- **SDK:** `.NET 11 GA` pinned by `global.json` (`11.0.100`). Do **not** use system `dotnet` (e.g. 9.x) — resolve `D:\Desarrollo\sdks\dotnet11-ga\dotnet.exe` and set `DOTNET_ROOT=D:\Desarrollo\sdks\dotnet11-ga`.
- **Android:** Use `.\build_and_deploy.ps1` (always incremental; **never** pass `-t:Rebuild`). Keep `EmbedAssembliesIntoApk=true` and `AndroidLinkMode=None` in Debug (`r8` in Release).
- **Windows:** Use `.\run_windows.ps1` (or `.\run_windows.ps1 -Build`). Target is `net11.0-windows10.0.19041.0` (`WindowsPackageType=None`).
- **Short build logs:** When invoking `dotnet build` directly (e.g. `MALPlus.Core\MALPlus.Core.csproj`), pass `-clp:ErrorsOnly -nologo` (or `-v:q -nologo`) to avoid multi-kilobyte MSBuild output.
- **Routing boundaries:** Do not modify `AppShell.xaml.cs` (`BuildSections` uses reflection on `ShellSection`) or `Services\Navigation\BackRouter.cs` unless the task explicitly involves routing.
