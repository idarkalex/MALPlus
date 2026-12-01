# MAL+ v0.8.1

## ✨ New & Redesigned

### Windows Desktop Edition Redesign
- **Complete Desktop UI Overhaul:** Dedicated navigation sidebar with quick access to Discover, Anime/Manga lists, Seasonal, Top rankings, Calendar, Recommendations, and Articles.
- **Quick Inspector Drawer:** Single-clicking any card in lists opens a side quick-view drawer with full synopsis, metadata, genres, trailer playback, and inline status/episode/score editing.
- **2-Column Desktop Details Page:** Panoramic blurred hero banner, floating quick actions, 8 horizontal section tabs, and an integrated video/trailer overlay.

### Discover Hub & Home Experience
- **New Bento Discover Hub:** Completely redesigned Discover tab with **Today's Pick** hero, **Continue Watching** with real airing schedules/countdowns, daily-rotating personalized rails, Trending, Rising, and Spotlight sections.
- **Instant Stale-While-Revalidate Startup:** Cached Discover rails and airing data render immediately on launch and refresh silently in the background.
- **AnimeThemes & ANN Integrations:** Built-in OP/ED player and improved Anime News Network article viewing.

### Lists, Cards & Media Viewer
- **Full-Screen Cover Viewer:** Tap any cover on Details pages to view it in high quality with pinch/double-tap zoom, **Save** to Pictures, and **Share**.
- **Detailed List Enhancements:** Visible user tag pills on list cards, clickable episode/chapter/volume progress badges for fast editing, and dynamic card height for multi-line titles.
- **Poster Card Badges & Indicators:** Repositioned episode/countdown chips to bottom-left, added shadowed tag/note icons on bottom-right, and added independent toggles for **Show poster tags** and **Show poster notes** in Settings & Visual Studio.
- **Visual Studio Onboarding:** Interactive layout & theme setup with real live poster previews.

### Settings & Updates
- **Cleaner Navigation & Preferences:** Moved `PREFERENCES` above `BROWSE & RANKINGS` in More, moved `ABOUT & FEEDBACK` above `ACCOUNT` in Settings with a direct **View changelog** action, and added a 7-day snooze when choosing **Later** on update prompts.
- **Content Filter Clarity & Defaults:** `Mature` (allows suggestive PG-13/R+ titles while hiding explicit 18+ content) is now the default content filter, with clearer descriptions across `Safe`, `Mature`, and `Unfiltered`.

## 🐛 Fixes
- **Missing Library Entries:** Fixed MAL `nsfw="gray"` titles (such as PG-13 / mild ecchi entries) disappearing from user lists and showing as *"Not on list"* on details pages; library syncs now always fetch all user entries regardless of catalog filter.
- **Airing Countdowns & Multi-Stage Series:** Fixed AniList airing lookup prioritizing `RELEASING` over `FINISHED` stages, preserved valid cached episode counts, and fixed airing countdown tags on cards.
- **Startup & Tab Switching:** Eliminated blank `Discover > Anime list` transitions and ensured primary tabs settle cleanly on launch.
- **Menu & Sheet Borders:** Fixed full-width bottom `OptionsSheet` hairlines to render only on the top edge with flush side/bottom edges.
- **Windows Stability:** Fixed WinUI layout/clip crashes when switching presets in Visual Studio and when opening anime details from Anime List with Quick Inspector active.
