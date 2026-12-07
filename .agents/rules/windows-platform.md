---
trigger: glob
globs: "**/Platforms/Windows/**, MALPlus/MauiProgram.cs, MALPlus/Views/Desktop/**"
description: Windows WinUI 3 and MauiProgram handler workarounds for MAL+.
---

# Windows & MauiProgram Workarounds

- **WinUI CollectionView hang (`MauiProgram.cs`):** Preserve `EnsureKeepScrollOffset` (`ItemsUpdatingScrollMode = KeepScrollOffset`) on `CollectionViewHandler2` to prevent the `AppHangB1` layout deadlock on `ItemsSource` updates.
- **Pull-to-refresh on Windows:** `RefreshViewHandler` intentionally clears `RefreshContainer.Visualizer` and resets `IsRefreshing = false`.
- **Unpackaged image loading (`WindowsPackageType=None`):** Keep `WindowsFileImageSourceService`, the bare/SVG→PNG mappers in `MauiProgram.cs`, and the `CopyAssetsForWindowsUnpackaged` MSBuild target in `MALPlus.csproj`.
- **Desktop navigation & input:** Windows `AppShell` uses locked flyout `DesktopSidebar` (`FlyoutWidth = 220`), `DesktopInputHandler`, and routes `animedetails` to `Views.Desktop.DesktopAnimeDetailsPage`.
- **Android Media3 player:** Keep `NativeVideoView` / `NativeVideoViewHandler` wired over `AndroidX.Media3` (`ExoPlayer`), as MAUI 11 omits `MediaElement`.
