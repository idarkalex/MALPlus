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
