---
trigger: glob
globs: "MALPlus.Core/**/*.cs"
description: Core ViewModel, networking, caching, and serialization rules for MALPlus.Core.
---

# MALPlus.Core Rules

- **Nullability & MVVM:** `MALPlus.Core` compiles with `Nullable=disable`, `EnableDefaultCompileItems=false` (only `XShared\**\*.cs`, `Models\**\*.cs`, `BBCode\**\*.cs`, and `Adapters\**\*.cs` are glob-included — any `.cs` added outside those 4 folders must be added explicitly in `MALPlus.Core.csproj`), and `MvvmLightLibsStd10` (`ViewModelBase`, `SimpleIoc.Default`, `ViewModelLocator`, `ResourceLocator`). Do not migrate to `CommunityToolkit.Mvvm` unless explicitly requested on a dedicated branch.
- **Observable collections:** Use `SmartObservableCollection<T>.AppendRange(...)` for incremental appends so WinUI `ItemsView` receives per-item `Add` notifications rather than a mid-scroll `Reset`.
- **Serialization:** `System.Text.Json` everywhere. API payloads use `AppJson.Options` (`MALPlus.XShared.Utils`); the disk cache uses `MauiDataCache.CacheSerializerOptions`. Keep `[JsonPropertyName]` consistent per file.
- **MAL HTTP & scraping:** Preserve `Query._anonymousClient` `DesktopUserAgent` (Chrome desktop UA) — MAL returns stripped pages/empty JS shells to mobile UAs. Keep `TenraiClient` rate limiting (`SemaphoreSlim(3,3)`, 300ms spacing) and `AnimeThemesHelper` backoff.
- **Event lifetime:** Every `+=` subscription on `ViewModelLocator.*`, `Settings.*Changed`, or `ThemeService.ThemeChanged` must match the exact event name in its `-=` cleanup (e.g. `OnNavigatedFrom()`).
