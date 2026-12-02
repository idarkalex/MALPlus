# MAL+ v0.8.2

Follow-up release addressing fixes and performance/UI polish items derived from v0.8.1.

## 🐛 Fixes & Polish
- **Navigation & Tab Preloading:** Staggered background preloading across primary tabs (`Anime`, `Manga`, `More`, and `Discover`) so the active tab settles cleanly on startup without competing for UI/network resources, and avoided redundant credential vault reads.
- **Discover & Poster Performance:** Switched mobile Discover rails to virtualized `CollectionView` items with dynamic card sizing, improved poster image recycling, and added cached local-file reads for blurred hero backgrounds (`BlurHeroView`).
- **Windows Image Loading & Stability:** Added a bounded in-memory poster cache and non-blocking file reads in `WindowsFileImageSourceService` for smoother scrolling on Windows Desktop.
- **Share Cards Coherence:** Fixed Share poster rendering across all entry states and media types — `Movie` and `One-shot` formats no longer display episode progress bars, `Plan to Watch` / `Plan to Read` cards hide the empty progress bar and differentiate anime vs. manga, `Completed` entries without a known episode total avoid redundant labels, manga volume tracking (`Volumes` / `vol`) is respected, rewatch/reread counts (`Rewatched N×` / `Reread N×`) are preserved, and score-only edits keep the entry's real status instead of defaulting to Watching.
- **Rounded Share Card Output & Preview:** Generated Share Card PNGs now export directly with rounded transparent corners; the Share Preview sheet removes the extra outer frame, enlarges the card preview, removes the native Android underline/top padding from the message box, and fits cleanly without scrolling.
- **Visual Studio Onboarding:** Re-shown once on startup for v0.8.2 without altering existing user preferences (only new users receive the default preset values).
