# MAL+ v0.9.2

## ⚠️ Upgrading from v0.9.0 / v0.9.1 (Android)
- **If the in-app update fills to 100% and nothing happens**, you are affected by a missing install permission in **v0.9.0 / v0.9.1**.
- Please **download and install this APK manually once** from:
- https://github.com/idarkalex/MALPlus/releases/latest
- Your data and login will be preserved (no need to uninstall first). Starting from **v0.9.2**, in-app auto-updates work again for future releases.

## 🐛 Fixes
- **Android Auto-Update:** Restored `REQUEST_INSTALL_PACKAGES` in `AndroidManifest.xml` (accidentally dropped in `v0.9.0`).
- **Update Error Feedback:** Installer errors are now surfaced in the update dialog (`Update failed: ...`) instead of closing silently.

---

# MAL+ v0.9.1

This update brings **Stats, Wrapped, Notifications & Home Screen Widgets**, along with much smoother scrolling on Android and visual polish across Android and Windows.

> **Experimental Features:** Notifications, Stats, Wrapped, and Widgets are still **experimental**. Notifications are **off by default** — you can enable them in **Settings → Notifications**. If you spot any bugs or weird numbers, please let us know on [GitHub Issues](https://github.com/idarkalex/MALPlus/issues).

## ✨ What's New
- **Wrapped:** Relive your anime & manga year in an animated story recap with background music, shareable images, and 1080p MP4 video export. Launch it right from the **What's New** popup or **Stats**.
- **Stats:** Explore your **All-Time** and yearly library analytics — watch time, mean score vs MAL, top genres & studios, score distribution, release decades, formats, sources, and activity streaks.
- **Notifications (off by default):** Get alerted when new episodes air or when you have new MAL notifications. Old notifications won't spam you when turning them on.
- **Android Home Screen Widgets:** Two new widgets to track **Airing Today / Calendar** and **Continue Watching** straight from your home screen.

## ⚡ Performance & Fixes
- **Much smoother 120Hz scrolling on Android:** Redesigned native poster & list cards make scrolling noticeably faster and lighter on memory.
- **Faster & fuller lists:** Fixed slow loading on **Seasonal Anime** and unlocked full results on **Adapted to Anime**.
- **Better layout & consistency:** Improved **Compact Hero** alignment and spacing across different screen sizes, fixed **Discover** chip formatting (`Movie`) and rounded-rectangle poster chips on both Android and Windows.
- **Wrapped audio & export fixes:** Lightweight cached audio for smoother playback, fixed missing score symbols and truncated ratings on shared recap images.

---

# MAL+ v0.9.0

**16 New Dark & AMOLED Themes**, a huge **120Hz scrolling & startup performance** overhaul, **Windows Desktop** packaging, and the kickoff of our **Google Play Store publishing goal**!

## 🎨 16 New Dark & AMOLED Themes (Main Highlight)
- **8 Handcrafted Palettes × 2 Modes:** Choose from **Midnight Blue**, **Crimson Night**, **Emerald Forest**, **Violet Dusk**, **Sakura Night**, **Amber Obsidian**, **Cyber Cyan**, and **Nordic Slate** — each available in both **Dark** and pure-black `#000000` **AMOLED** variants.
- **Customize Your Look:** Live-preview themes, library layouts, and hero styles directly in the refreshed **Customize your look** setup and Settings.
- **Consistent Dynamic Theme Tokens:** Unified `DynamicResource` styling across library cards, chips, details, and overlays.

## 🚀 Google Play Store Goal
- **Road to Google Play:** We are officially starting our goal to publish MAL+ on the **Google Play Store** (a symbolic **$25** Ko-fi milestone solely for the Play Console registration fee — MAL+ remains 100% free, ad-free, and open-source forever, with De-Googled APK & Obtainium support untouched).

## ⚡ 120Hz Scrolling & Performance Overhaul
- **Android Thumbnail Cache:** Added an in-memory `Rgb565` downsampled thumbnail cache (`AndroidPosterThumbnailCache`) with ahead-of-scroll pre-decoding, eliminating scroll stutters and poster flashing while keeping full-resolution artwork on detail pages.
- **List & Grid Fluidity:** Switched Detailed List rows to uniform `MeasureFirstItem` sizing, compiled `x:DataType` bindings across list cards, Search, Settings, and Details pages, and eliminated status-switch hydration stalls.
- **Clean Scroll Reset:** Switching between Anime, Manga, Seasonal, Top, or status filters (Watching, Completed, Plan to Watch, All) now cleanly resets scroll to the top, while preserving position when returning from Details.

## ✨ Features, Desktop & Reliability
- **Music & OP/ED Search:** Search themes and music directly via `ThemeSearchQuery` with improved YouTube search fallback.
- **Local Backup & Skipped Episodes:** Added `AppBackup` support and skipped-episode tracking (`DataCache.SkippedEpisodes`), plus pull/button refresh in Anime Details.
- **Windows Desktop Edition:** Added Windows installer (`MALPlus-Setup-v0.9.0.exe`) and MSIX publishing scripts, smart-cropped hero banners, and desktop input polish.
- **Test Suite:** Added `MALPlus.Tests` (103 unit tests covering matching, air-time calculations, URLs, themes, and scraping).
