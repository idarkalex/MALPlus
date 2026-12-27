# MAL+ v0.9.4 (Hotfix)

> **Hotfix for Android:** Fixes a critical issue introduced in **v0.9.3** where list entries could disappear while scrolling back up. All changes from **v0.9.3** are included below.

## 🐛 Hotfix
- **Android List Scrolling Glitch:** Fixed an issue where entries in detailed list view could vanish into blank space when scrolling back up and reappear randomly later.
- **Live Updates While Scrolling (Android):** Poster cards now stay reliably up to date with progress, score, and status changes after scrolling past them and returning.

---

# MAL+ v0.9.3

## ⚠️ Updating from a version older than v0.9.2 (Android)
- If the in-app updater stops at 100% or doesn't open the installer, download and install the latest APK **manually once** from **[GitHub Releases](https://github.com/idarkalex/MALPlus/releases/latest)**.
- Your login and data are safe — **no need to uninstall first.** From v0.9.2 onward, in-app updates work normally.

This update brings **Interest Stacks**, a **consistent new look across every screen**, **faster page loading on Windows**, a **smoother pull-to-refresh experience on Android**, and a long list of fixes and reliability improvements across the app.

## ✨ What's New
- **Live Airing Countdowns:** Episode countdown timers now tick down live every minute using your device's clock (zero extra network calls, paused automatically in the background).
- **Interest Stacks (Android & Windows):** Browse curated user collections with notes directly from any anime or manga details page (under **Recommendations**), filter by stacks with notes, and open any stack to explore its entries.
- **Redesigned Settings & More:** Settings and all of its subpages now share the same clean top bar and navigation, with categories organized into three clearer groups (**Visual & Display**, **Library & Schedule**, and **Alerts, Social & Data**). Rows in **More** now include helpful subtitles for consistent spacing.
- **Check for Updates Shortcut:** Quickly check for the latest release right from **About & Feedback** on both **More** and **Settings**.
- **Smarter "What's New" Popup:** Once you dismiss it or open Wrapped, it won't pop up again after future updates.
- **Better Error & Retry Feedback:** Pages that fail to load now show a clear retry option instead of leaving you stuck on a blank or spinning screen.
- **Unified Pull-to-Refresh (Android):** A smoother, consistent pull-to-refresh indicator now works across lists and pages.
- **Important Maintainer Notices:** Added silent support for optional in-app announcements so you can be notified if a manual update from GitHub is ever needed.

## 🎨 Visual Consistency
- **Unified Headers & Back Navigation:** Secondary pages across the app—including History, Notifications, Messages, Friends, Friends Activity, Videos, Recommendations, Stats, Forums, Clubs, List Comparison, Calendar, Interest Stacks, Profile, Articles, and Settings—now share the same header layout, title sizing, and back button.
- **Consistent Buttons, Chips & Cards:** Aligned filter chips, action buttons, floating back buttons on hero pages, and theme-aware muted text colors so light accents and AMOLED themes look cohesive everywhere.

## ⚡ Performance & Reliability
- **Faster Windows Experience:** Improved how posters and artwork are decoded and cached on Windows so pages load much more smoothly and switching tabs feels snappier.
- **Smoother Discovery & Startup:** Faster Today's Pick refresh on day rollover, sharper discovery artwork, and better background pre-warming without slowing down the first screen.
- **Forums, Calendar, Stats & Wrapped:** Improved airing schedule accuracy, calendar updates, forum browsing/posting, notification checks, and Wrapped playback & export reliability.

## 🐛 Fixes
- **Login & First-Run Setup:** Ensured you are always asked to sign in first and that the Visual Setup wizard only appears cleanly **after** login completes.
- **Android Widgets & Background Alerts:** Reliability fixes for home screen widgets and background notification checks.
- **Windows Stability & Tray Support:** Fixes for desktop input handling, crash logging, and system tray behavior.
- **General Security & Bug Fixes:** Hardened API authorization handling, image loading guards, and link parsing.

---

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
