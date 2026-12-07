<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/brand-header.png" />
    <source media="(prefers-color-scheme: light)" srcset="Branding/brand-wordmark-dark-alt.png" />
    <img src="Branding/brand-wordmark-dark-alt.png" width="280px" alt="MAL+ (MALPlus) Logo" />
  </picture>
</p>

<h1 align="center">MAL+ (MALPlus) — Enhanced MyAnimeList Client for Android &amp; Windows</h1>

<p align="center">
  <strong>Fast. Pure. Private.</strong><br>
  Track anime and manga with native gestures, stream opening and ending themes, find hidden gems, and keep it all free of ads and telemetry.
</p>

<p align="center">
  <a href="https://github.com/idarkalex/MALPlus/releases/latest"><img src="https://img.shields.io/badge/Android-Download%20APK-0066FF?style=for-the-badge&logo=android&logoColor=white" alt="Download Android APK" /></a>
  &nbsp;
  <a href="https://github.com/idarkalex/MALPlus/releases/latest"><img src="https://img.shields.io/badge/Windows-Setup%20(.exe)-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Download Windows Setup" /></a>
  &nbsp;
  <a href="https://malplus.vercel.app"><img src="https://img.shields.io/badge/Website-malplus.vercel.app-101B2E?style=for-the-badge&logo=vercel&logoColor=white" alt="Official Website" /></a>
</p>

<p align="center">
  <a href="https://github.com/idarkalex/MALPlus/releases/latest"><img src="https://img.shields.io/github/v/release/idarkalex/MALPlus?color=0066FF&label=Release&logo=github" alt="Latest Release" /></a>
  <a href="https://github.com/idarkalex/MALPlus/releases"><img src="https://img.shields.io/github/downloads/idarkalex/MALPlus/total?color=0066FF&logo=android&label=Downloads" alt="Total Downloads" /></a>
  <a href="https://github.com/idarkalex/MALPlus/stargazers"><img src="https://img.shields.io/github/stars/idarkalex/MALPlus?style=flat&color=0066FF&logo=github" alt="GitHub Stars" /></a>
  <a href="LICENSE.md"><img src="https://img.shields.io/github/license/idarkalex/MALPlus?color=0066FF" alt="GPL-3.0 License" /></a>
  <img src="https://img.shields.io/badge/Android-7.0%2B-3DDC84?logo=android&logoColor=white" alt="Android 7.0+" />
  <img src="https://img.shields.io/badge/Windows-Preview%20(WIP)-0078D4?logo=windows&logoColor=white" alt="Windows Preview (WIP)" />
  <img src="https://img.shields.io/badge/.NET-11%20MAUI-512BD4?logo=dotnet&logoColor=white" alt=".NET 11 MAUI" />
</p>

<p align="center">
  <a href="#why-mal">Why MAL+</a> &bull;
  <a href="#features">Features</a> &bull;
  <a href="#screenshots">Screenshots</a> &bull;
  <a href="#windows-desktop-edition-redesigned-ui--preview">Windows (WIP)</a> &bull;
  <a href="#install">Install</a> &bull;
  <a href="#build-from-source">Build</a> &bull;
  <a href="#community">Community</a>
</p>

---

## Why MAL+

| | Official MyAnimeList app | **MAL+** |
|---|:---:|:---:|
| **Ads and tracking** | ❌ Ads and analytics | ✅ **Ad-free, zero telemetry** |
| **Navigation** | ⚠️ WebViews, sluggish tab switches | ✅ **Native Android gestures** |
| **Openings and endings** | ❌ None | ✅ **Built-in AnimeThemes player** |
| **Offline resilience** | ❌ Blank screens, failed loads | ✅ **Instant start with resilient offline cache** |
| **Discovery** | ❌ Basic search and rankings | ✅ **Recommendations, OP/ED roulette, filters** |
| **De-Googled devices** | ❌ Needs Google Play Services | ✅ **Standalone: GrapheneOS, LineageOS, microG** |
| **Customization** | ❌ Fixed layout | ✅ **Poster tags, format chips, score modes** |

<sub>Comparison with the official Android app, as of this writing.</sub>

---

## Features

**Track everything your way**

- **Full library management.** Two-way sync with MyAnimeList: scores, watched episodes, reading volumes, status tags, rewatching progress and private notes.
- **3 Library View Styles.** Switch seamlessly between **Modern Grid** (2–5 columns), **Compact Seamless** (edge-to-edge posters with overlaid titles) and **Detailed List** (horizontal cards with custom tags, airing pills and inline `+/-` steppers).
- **11 Dark-First Themes.** Choose between **Midnight Blue**, **Dark AMOLED**, **Real Dark** (`#000000`), and 8 accent variants, with live preview in Visual Setup.
- **Customizable poster cards.** Format chips (TV, OVA, Movie...), score display modes (community rating, personal score or hidden) and release season tags.
- **Redesigned Anime & Manga Details.** Blurred poster hero, tap-to-zoom full-screen cover viewer with save & share, airing countdowns, cast, franchise relations and reviews.
- **Share Cards.** Generate crisp visual cards for any anime or manga showing your status, progress bar, personal score and community rating ready to share anywhere.
- **Native forums & More hub.** Categorized More hub (*Browse & Rankings*, *Community & Media*, *Social & Activity*), ANN news & articles, clubs, friends activity and MAL forums.

**Listen**

- **Integrated AnimeThemes player.** Native WebView video and audio playback for openings (OP) and endings (ED), right inside anime details or the seasonal catalog.

**Discover**

- **Today's Pick & Continue Watching.** Daily featured pick plus a live Continue Watching rail with real airing dates and new-episode indicators.
- **Explore Bento Hub.** *Your Calendar*, *Global Schedule*, *Random Anime / Manga* roulette with custom filters, *Season OP/ED* and *Shuffle Themes*.
- **"Picked For You" & Adapted to Anime.** Personalized recommendations from your scores, genre catalog, Hidden Gem finder and manga-to-anime filter.

**Feel fast, stay private**

- **Fluid dark-first interface.** Instant tab switching across root sections, swipe gestures between libraries and a bottom bar anchored across the root sections.
- **Built-in updater.** Daily background checks and a one-tap manual check, with the full changelog.
- **100% local.** No third-party telemetry, tracking or analytics. Diagnostics and crash logs can be exported from Settings as a `.txt` bundle through the Android share sheet.

---

## Screenshots

<table align="center">
  <tr>
    <td align="center"><img src="images/preview-library.png" alt="Modern Grid (Midnight Blue)" width="210px" /><br><sub><b>Modern Grid (Midnight)</b></sub></td>
    <td align="center"><img src="images/preview-amoled.png" alt="Dark AMOLED Theme" width="210px" /><br><sub><b>Dark AMOLED Theme</b></sub></td>
    <td align="center"><img src="images/preview-compact.png" alt="Compact Seamless Grid" width="210px" /><br><sub><b>Compact Seamless</b></sub></td>
  </tr>
  <tr>
    <td align="center"><img src="images/preview-list.png" alt="Detailed List View" width="210px" /><br><sub><b>Detailed List</b></sub></td>
    <td align="center"><img src="images/preview-discover.png" alt="Discover Hub" width="210px" /><br><sub><b>Discover Hub</b></sub></td>
    <td align="center"><img src="images/preview-details.png" alt="Anime Details" width="210px" /><br><sub><b>Anime Details</b></sub></td>
  </tr>
  <tr>
    <td align="center"><img src="images/preview-manga.png" alt="Manga Library" width="210px" /><br><sub><b>Manga Library</b></sub></td>
    <td align="center"><img src="images/preview-share-card.png" alt="Share Card" width="210px" /><br><sub><b>Share Card</b></sub></td>
    <td align="center"><img src="images/preview-more.png" alt="More Hub" width="210px" /><br><sub><b>More Hub</b></sub></td>
  </tr>
</table>

---

## Windows Desktop Edition *(Redesigned UI · Preview)*

MAL+ brings a **redesigned native desktop interface** to Windows 10/11, built for widescreen displays with a persistent navigation sidebar, widescreen Today's Pick hero, Explore bento cards, and high-density grids:

- **High-Density Desktop Grid:** Browse your entire watching and reading collections with responsive multi-column layouts (up to 8+ posters per row) and instant status filter chips.
- **Widescreen Discover Hub:** Full-width *Today's Pick* hero banner, *Continue Watching* with live new-episode pills, *Explore* bento shortcuts and *Picked For You*.
- **Redesigned Details & Theme Player:** Rich anime/manga details with franchise relations, airing countdowns and native AnimeThemes OP/ED playback.

<table align="center">
  <tr>
    <td align="center"><img src="images/preview-windows-library.png" alt="MAL+ Windows Library Grid" width="290px" /><br><sub><b>Desktop Library Grid</b></sub></td>
    <td align="center"><img src="images/preview-windows-discover.png" alt="MAL+ Windows Discover Hub" width="290px" /><br><sub><b>Widescreen Discover Hub</b></sub></td>
    <td align="center"><img src="images/preview-windows-details.png" alt="MAL+ Windows Anime Details" width="290px" /><br><sub><b>Anime Details &amp; Relations</b></sub></td>
  </tr>
</table>

> ⚠️ **Status:** Early preview builds (`MALPlus-Setup-*.exe`) are now available in **[GitHub Releases](https://github.com/idarkalex/MALPlus/releases/latest)**! Active development remains focused primarily on **Android**, though improvements to our shared `.NET MAUI` + `MALPlus.Core` base carry over to Windows too. See the [Windows announcement in Discussions](https://github.com/idarkalex/MALPlus/discussions/12) for details and feedback.

---

## Install

Download the installer for your platform from the **[latest release](https://github.com/idarkalex/MALPlus/releases/latest)**:

### Android
1. Download **`com.idarkalex.malplus-arm64.apk`** *(recommended for modern phones & tablets; use `x86_64.apk` for emulators/x64 devices)*.
2. Open it on your device. If Android asks, allow *Install unknown apps* for your browser or file manager.
3. Sign in with your MyAnimeList account. Future updates arrive through the built-in updater.
   - *Optional for Android [Obtainium](https://obtainium.imranr.dev/) users:* if you already have Obtainium installed on your phone, you can **[add MAL+ to Obtainium in 1 tap](https://apps.obtainium.imranr.dev/redirect?r=obtainium://app/%7B%22id%22%3A%22com.idarkalex.malplus%22%2C%22url%22%3A%22https%3A%2F%2Fgithub.com%2Fidarkalex%2FMALPlus%22%2C%22author%22%3A%22idarkalex%22%2C%22name%22%3A%22MAL%2B%22%7D)** *(requires the Obtainium app on Android; desktop browsers cannot open `obtainium://` links)*.

> **De-Googled friendly.** MAL+ needs no Google Play Services or proprietary frameworks. It runs on stock Android and on GrapheneOS, CalyxOS, LineageOS and microG.

### Windows *(Early Preview)*
1. Download **`MALPlus-Setup-*.exe`** from the latest release.
2. Run the installer and sign in with your MyAnimeList account.

---

## Under the hood

<details>
<summary><b>Architecture and tech stack</b></summary>

<br>

| Layer | Technology |
|---|---|
| **Framework** | .NET 11.0 GA + .NET MAUI workload |
| **Platform target** | Android 7.0 (API 24) to Android 17 (API 37) · Windows 10 / 11 (x64) |
| **Architecture** | MVVM with `CommunityToolkit.Mvvm` and DI service locators |
| **Media playback** | Unified `WebView` OP/ED player with AnimeThemes & YouTube fallback |
| **Graphics** | SkiaSharp (Android & Windows) |
| **Metadata providers** | **Tenrai API** (fast catalogue and episodes fallback), **MyAnimeList API** (user library and auth), **AnimeThemes GraphQL** (openings and endings) |
| **Storage and cache** | Private app storage JSON caches with bounded TTL and stale-while-revalidate degradation |

</details>

---

## Build from source

> **New to Android development?** Follow the step-by-step **[Development and Build Guide](docs/DEVELOPMENT_AND_BUILD.md)** for toolchain setup, device configuration and contribution tips.

**Prerequisites:** Windows 10/11 or Linux with the Android SDK, the [.NET 11 SDK](https://dotnet.microsoft.com/) (GA pinned in `global.json`), the MAUI workload (`dotnet workload install maui-android` / `maui-windows`), JDK 21 and Android SDK build tools 36.0.0+ with platform 37.

**Dev loop** (incremental build and deploy over adb, WiFi or USB):

```powershell
# Auto-detects the connected device and compiles incrementally
.\build_and_deploy.ps1

# Or target a device explicitly
.\build_and_deploy.ps1 -Device "192.168.1.XXX:PORT"
```

> Builds must stay incremental. Avoid `dotnet build -t:Rebuild`, which discards the build caches.

**Release build:**

```bash
dotnet build MALPlus/MALPlus.csproj -f net11.0-android37.0 -p:Configuration=Release
```

---

## Community

- **Found a bug?** Open a **[bug report](https://github.com/idarkalex/MALPlus/issues/new?template=bug_report.yml)** with your device model, Android version and the diagnostic log exported from *Settings > Diagnostics and logs*.
- **Have an idea?** Send a **[feature request](https://github.com/idarkalex/MALPlus/issues/new?template=feature_request.yml)**.
- **Want to contribute?** Read the **[contributing guidelines](CONTRIBUTING.md)** before opening a pull request.

---

## Credits

MAL+ exists thanks to the open-source community:

- **[idarkalex](https://github.com/idarkalex)**: project creator and maintainer, responsible for the modern .NET 11 MAUI rewrite, Windows edition, architecture, and performance work.
- **[Drutol](https://github.com/Drutol)**: author of the original [MALClient](https://github.com/Drutol/MALClient) (UWP / Xamarin), the legacy foundation of this client.
- **[Tenrai API](https://api.tenrai.org)**: fast, reliable anime and manga metadata and episode catalogue.
- **[AnimeThemes](https://animethemes.moe)**: an open repository of high-definition anime themes (OP/ED).
- **[MyAnimeList](https://myanimelist.net)** and **[AniList](https://anilist.co)**: the communities and databases that make this app possible.

---

## License & Privacy

MAL+ is open-source software under the **[GNU General Public License v3 (GPLv3)](LICENSE.md)**. See our **[Privacy Policy](PRIVACY_POLICY.md)** for full details on local storage and zero telemetry.

<sub>MyAnimeList is a registered trademark of MyAnimeList, LLC. MAL+ is an independent open-source client and is not affiliated with or endorsed by MyAnimeList.</sub>
