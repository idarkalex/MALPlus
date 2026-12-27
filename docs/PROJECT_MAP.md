# MAL+ Project Architecture Map

This document maps the current structure of **MAL+** across `MALPlus` (MAUI UI & platform layer), `MALPlus.Core` (shared ViewModels, BL, networking, caching, models), `MALPlus.Tests`, and `scripts/` after the partial-class refactoring.

---

## 1. Solution Overview

| Project | Target(s) | Key Dependencies | Purpose |
|---|---|---|---|
| `MALPlus` | `net11.0-android37.0`, `net11.0-windows10.0.19041.0` (`WindowsPackageType=None`) | `Microsoft.Maui.Controls` (`11.0.10`), `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `SkiaSharp.Views.Maui.Controls` | XAML Views, Custom Controls, Platform Services/Adapters, Android & WinUI 3 entry points |
| `MALPlus.Core` | `net11.0` (`Nullable=disable`, default compile items enabled) | `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `HtmlAgilityPack`, `System.Text.Json` | ViewModels, Business Logic (`BL`), API Clients (`Comm`), Disk Caching (`DataCache`), Models, BBCode |
| `MALPlus.Tests` | `net11.0` | `xunit` (`2.9.3`), `Microsoft.NET.Test.Sdk` | Unit tests for `MALPlus.Core` (`InternalsVisibleTo`) |

---

## 2. Split Master Classes (Partial Files Index)

### `MALPlus` (UI & Services)
- **`Views/AnimeDetailsPage.xaml`** + `.xaml.cs` + 12 partials:
  `Lifecycle`, `Tabs`, `ContentTaps`, `Hero`, `DetailsSheet`, `Episodes`, `Scrolling`, `State`, `Characters`, `Video`, `Poster`, `Cards`
- **`Views/AnimeListPage.xaml`** + `.xaml.cs` + 6 partials:
  `Panels`, `Routing`, `PosterSheet`, `Scrolling`, `Inspector`, `Navigation`
- **`Views/LogInPage.xaml`** + `.xaml.cs` + 7 partials:
  `OAuth`, `WebOverlay`, `AuthNavigation`, `Consent`, `AutoFill`, `WindowsSession`, `FormLoad`
- **`Views/DiscoverHomePage.xaml`** + `.xaml.cs` + 6 partials:
  `Rails`, `Feed`, `DailyPick`, `Cards`, `Taps`, `Insets`
- **`Controls/OptionsSheet.xaml`** + `.xaml.cs` + 5 partials:
  `Present`, `UpdatePrompt`, `Prompts`, `GitHubStar`, `SharePreview`
- **`Controls/AnimePosterCard.xaml`** + `.xaml.cs` + 4 partials:
  `Tags`, `Layout`, `QuickStep`, `PosterImage`
- **`Controls/AnimePosterGrid.xaml`** + `.xaml.cs` + 2 partials:
  `Layout`, `WinRows`
- **`Services/VideoWebViewHelper.cs`** + 2 partials:
  `HtmlBuilders`, `Windows`

### `MALPlus.Core` (ViewModels, Comm & Utils)
- **`XShared/ViewModels/Details/AnimeDetailsPageViewModel.cs`** + 17 partials:
  `Changes`, `UiCommands`, `Populate`, `DetailsRows`, `Init`, `LoadRelated`, `UiDisplay`, `HeroState`, `Properties`, `Tabs`, `LoadDetails`, `LoadEpisodes`, `AddRemove`, `LoadReviews`, `AirInfo`, `Navigation`, `ui`
- **`XShared/ViewModels/Main/AnimeListViewModel.cs`** + 7 partials:
  `AnimeListViewModels.ui`, `Seasonal`, `Fetch`, `Displayed`, `Paging`, `Sorting`, `Status`
- **`XShared/ViewModels/AnimeItemViewModel.cs`** + 4 partials:
  `AnimeUpdate`, `Display`, `AirCountdown`, `Prompts`
- **`XShared/ViewModels/SettingsViewModelBase.cs`** + 5 partials:
  `Appearance`, `General`, `DisplaySort`, `Misc`, `Notifications`
- **`XShared/ViewModels/Main/ProfilePageViewModel.cs`** + 2 partials:
  `LoadProfile`, `Props`
- **`XShared/Comm/Discovery/HomeDiscoveryService.cs`** + 5 partials:
  `Personalized`, `Rails`, `Details`, `ContinueWatching`, `DailyPick`
- **`XShared/Utils/DataCache.cs`** + 5 partials:
  `Lists`, `TopArticles`, `Volatile`, `UserSeason`, `Details`
- **`XShared/Utils/Settings.cs`** + 1 partial (`Poster`)
- **`XShared/Utils/AnimeThemesHelper.cs`** + 1 partial (`Matching`)
- **`XShared/Comm/MagicalRawQueries/Forums/ForumTopicQueries.cs`** + 1 partial (`Presentation`)

---

## 3. Navigation, DI & Platform Wiring

- **DI Container:** `AppServices` (`MALPlus.Core/XShared/Utils/AppServices.cs`) wraps `IServiceCollection` / `IServiceProvider`.
  - `MauiProgram.CreateMauiApp()` calls `MauiViewModelLocator.RegisterDependencies()` (`MALPlus/Services/MauiViewModelLocator.cs`), which invokes `ViewModelLocator.RegisterBase()` + `ResourceLocator.RegisterBase()` and registers MAUI adapters (`MauiAdapters.cs`) and platform VMs (`MauiPlatformViewModels.cs`), including keyed `"manga"` `AnimeListViewModel`.
- **Root Navigation (`AppShell.xaml.cs`):**
  - **Android:** Single `ShellContent` (`//main`) hosting `MainTabsPage`, which mounts `DiscoverHomePage`, `AnimeListPage` (Anime & Manga), and `MorePage` in a visibility-switched `Grid` (`TabsHost`) paired with `BottomNavBar`.
  - **Windows:** Locked flyout (`DesktopSidebar`) with 4 `ShellContent` sections (`discover`, `anime`, `manga`, `more`), `DesktopInputHandler` for keyboard/mouse navigation, and `"animedetails"` routed to `Views/Desktop/DesktopAnimeDetailsPage`.
- **Push Routes (`AppShell.xaml.cs`):**
  `animedetails`, `animelist`, `login`, `search`, `calendar`, `profile`, `settings`, `articles`, `videos`, `forums`, `forumboard`, `forumtopic`, `forumnewtopic`, `history`, `feeds`, `friends`, `messaging`, `messagedetails`, `clubs`, `clubdetails`, `listcomparison`, `notifications`, `recommendations`, `character`, `staff`, `seasonthemes`, `randomtheme`, `welcomesetup`.
- **Video Playback:** Unified `WebView` player via `VideoOverlayController` + `VideoWebViewHelper*` + `ThemeVideoResolver` (AnimeThemes GraphQL -> YouTube search scrape).
- **Theme System:** `ThemeService` (`MALPlus/Services/ThemeService.cs`) manages 16 dark & AMOLED palettes (`0..15`, 8 palettes × Dark/AMOLED), updating `EmBackground`, `EmSheet`, `EmBorder`, `EmAccent`, and derived brush resources dynamically at runtime.

---

## 4. Folder Guide

- `MALPlus/Views/` (+ `Desktop/`): XAML pages and code-behind partials.
- `MALPlus/Controls/` (+ `Desktop/`): Reusable cards, grids (`AnimePosterGrid`, `AnimePosterCard`), `OptionsSheet` / `OptionsSheetHost`, `BottomNavBar`, `DesktopSidebar`, `AnimeQuickInspector`, `BlurHeroView`, `RecycledPosterImage`.
- `MALPlus/Services/`: Platform adapters (`MauiAdapters.cs`, `MauiAdapters.Ui.cs`, `MauiAdapters.Storage.cs`, `MauiDataCache.cs`), platform VMs (`MauiPlatformViewModels.cs`), `AppLog`, `AppUpdateService`, `ShareCardGenerator`, `ThemeService`, `VideoOverlayController`, `VideoWebViewHelper*`, `DebugSmokeRunner` (`#if DEBUG`).
- `MALPlus/Platforms/Android/` & `Platforms/Windows/`: Platform hosts (`MainActivity.cs`, `App.xaml.cs`), input/swipe observers, unpackaged WinUI image service (`WindowsFileImageSourceService`).
- `MALPlus.Core/XShared/BL/`: `InitializationRoutines`, `AiringInfoProvider`, `AiringDatumRepository`, `AnimeLibraryDataStorage`, `EnglishTitlesProvider`, `HandyDataStorage`, `MalHttpContextProviderBase`, `ShareManager`.
- `MALPlus.Core/XShared/Comm/`: `TenraiClient`, `Query`, `LibraryListQuery`, `AuthQuery`, `Anime/`, `Manga/`, `Discovery/`, `MagicalRawQueries/`, `Forums/`, `Articles/`, `Details/`, `Profile/`, `Search/`, `MalSpecific/`.
- `MALPlus.Core/Resources/`: Embedded `studios.zip` and `producers.json` (consumed by `StudioIconCache`).
- `scripts/`: Android ADB smoke & profiling scripts (`e2e_smoke.ps1`, `e2e_discovery.ps1`, `e2e_lists.ps1`).
