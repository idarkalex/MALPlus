---
trigger: glob
globs: "MALPlus.Core/**/*.cs"
description: Core ViewModel, networking, caching, and serialization rules for MALPlus.Core.
---

# MALPlus.Core Rules

- **Nullability & MVVM:** `MALPlus.Core` compiles with `Nullable=disable`, default SDK compile items (all `.cs` files in the project compile automatically), `CommunityToolkit.Mvvm` (`ViewModelBase : ObservableObject`, `RelayCommand`/`AsyncRelayCommand`), and `Microsoft.Extensions.DependencyInjection` via `AppServices` (`ViewModelLocator`, `ResourceLocator`).
- **Observable collections:** Use `SmartObservableCollection<T>.AppendRange(...)` for incremental appends (avoids mid-scroll `Reset` in WinUI `ItemsView`) and `ReplaceRange(...)` for full swaps rather than `Clear()` + item-by-item `Add(...)`.
- **Serialization:** `System.Text.Json` everywhere. API payloads use `AppJson.Options` (`MALPlus.XShared.Utils`); the disk cache uses `MauiDataCache.CacheSerializerOptions` / `FastCacheOptions`. Keep `[JsonPropertyName]` consistent per file.
- **MAL HTTP & scraping:** Preserve `Query._anonymousClient` `DesktopUserAgent` (Chrome desktop UA) — MAL returns stripped pages/empty JS shells to mobile UAs. Keep `TenraiClient` rate limiting (`SemaphoreSlim(3,3)`, 300ms spacing, `MaxAttempts=2`) and `AnimeThemesHelper` empty-theme cooldown / random-theme retries.
- **Event lifetime:** Every `+=` subscription on `ViewModelLocator.*`, `Settings.*Changed`, or `ThemeService.ThemeChanged` must match the exact event name in its `-=` cleanup (e.g. `OnNavigatedFrom()`).
