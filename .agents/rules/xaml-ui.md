---
trigger: glob
globs: "**/*.xaml, MALPlus/Controls/**/*.cs, MALPlus/Services/ThemeService.cs"
description: UI, XAML, theme tokens, font aliases, and custom control invariants for MAL+.
---

# MAL+ XAML & UI Rules

- **Theme tokens (`App.xaml` & `ThemeService.cs`):** Use `DynamicResource` for theme-switched tokens (`EmBackground`, `EmSheet`, `EmBorder`, `EmAccent`, `EmBorderBrush`, `EmBackgroundBrush`, `EmSheetBrush`, `EmAccentBrush`, `TabChipInactiveBg`, `TabChipInactiveText`). `ThemeService` supports 11 dark-first palettes (`0..10`) with runtime-updated accent colors (`EmAccent*`).
- **Dialogs & action sheets:** Use `OptionsSheet` / `OptionsSheetHost` instead of `DisplayAlert` / `DisplayActionSheet`.
- **Font aliases (`MauiProgram.cs`):** Use `Inter`, `InterMedium`, `InterSemiBold`, `InterBold`, and `FontAwesome` (4.7). Do not invent `InterRegular` or Fluent icon font names.
- **CollectionView / Poster grids:** Keep `AnimePosterGrid` (`UseWinRowGrid` / `PosterRow` on Windows) and `AnimePosterCard`'s `PosterImage.Source = null` reset on URL change / `BindingContext` recycle (except when `IsStandalone = true`), or `RecycledPosterImage` for list/rail thumbnails. In `StaffDetailsPage.xaml`, keep `ItemSizingStrategy="MeasureAllItems"` on `ProductionRolesList` unless explicitly tested with variable-height wrapped `FlexLayout` rows.
- **XAML SourceGen & Compiled Bindings:** MAUI 11 compiles XAML with `SourceGen` by default. When adding or editing `x:DataType`, ensure nested `DataTemplate`s also declare `x:DataType` or explicit `Source={x:Reference ...}`.
- **Shell navigation:** `AppShell.BuildSections()` builds root sections in C# (`MainTabsPage` on Android; 4 `ShellContent` tabs on Windows); register push routes in `AppShell`.
