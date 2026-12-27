---
trigger: glob
globs: "**/*.xaml, MALPlus/Controls/**/*.cs, MALPlus/Services/ThemeService.cs"
description: UI, XAML, theme tokens, font aliases, and custom control invariants for MAL+.
---

# MAL+ XAML & UI Rules

- **Theme tokens (`App.xaml` & `ThemeService.cs`):** Use `DynamicResource` for theme-switched tokens (`EmBackground`, `EmSheet`, `EmBorder`, `EmAccent`, `EmBorderBrush`, `EmBackgroundBrush`, `EmSheetBrush`, `EmAccentBrush`, `TabChipInactiveBg`, `TabChipInactiveText`). Do not hardcode `#80FFFFFF` or ad-hoc muted whites — use `{DynamicResource TabChipInactiveText}`. `ThemeService` supports 16 dark & AMOLED palettes (`0..15`, 8 palettes × Dark/AMOLED) with runtime-updated accent colors (`EmAccent*`).
- **Standard Page Header (`controls:PageHeader`):** Every new pushed/secondary page MUST use `<controls:PageHeader Title="..." />` in `Grid.Row="0"` (optional `Subtitle`, `TrailingContent`, `ShowBackButton`, `ShowBottomBorder`, `BackClicked`). Do not hand-code custom back arrows (`←`, `&#xf053;`, circles, or bare buttons). The unified back button is a 36×36 squircle (`HeaderBackButtonStyle`, `RoundRectangle 10`) with FontAwesome `&#xf060;` (`arrow-left`, 14px).
- **Global Typography & Component Styles (`App.xaml`):** Reuse global styles instead of re-declaring local copies:
  - Titles / text: `PageTitleStyle` (`InterBold` 18), `PageSubtitleStyle` (`Inter` 11.5), `BodyTextStyle` (`Inter` 13.5), `MutedTextStyle` (`Inter` 12).
  - Sections: `SectionHeaderStyle` + `SectionAccentBarStyle` + `SectionHeaderLabelStyle` (accent bar + uppercase `InterBold` 11), or `SectionLabelStyle` for standalone labels.
  - Surfaces & actions: `PanelStyle` (`EmSheet`, `EmBorderBrush`, `RoundRectangle 14`), `HeaderActionBorderStyle` (`34dp`, `RoundRectangle 8`), `TabChipButtonStyle` / `TabChipActiveButtonStyle` (`34dp`, `RoundRectangle 8`).
  - Filter / tab buttons: ALWAYS use `Button` with `TabChipButtonStyle` / `TabChipActiveButtonStyle` (switching `Style` in code-behind). Do not hand-code pill `Border` chips (`RoundRectangle 16`) with manual color lookups.
  - Converters: `ImageConverter` and `BoolVis` are already global in `App.xaml`.
- **Dialogs & action sheets:** Use `OptionsSheet` / `OptionsSheetHost` instead of `DisplayAlert` / `DisplayActionSheet`.
- **Font aliases (`MauiProgram.cs`):** Use `Inter`, `InterMedium`, `InterSemiBold`, `InterBold`, and `FontAwesome` (4.7). Do not invent `InterRegular` or Fluent icon font names.
- **CollectionView / Poster grids:** Keep `AnimePosterGrid` (`UseWinRowGrid` / `PosterRow` on Windows) and `AnimePosterCard`'s `PosterImage.Source = null` reset on URL change / `BindingContext` recycle (except when `IsStandalone = true`), or `RecycledPosterImage` for list/rail thumbnails. In `StaffDetailsPage.xaml`, keep `ItemSizingStrategy="MeasureAllItems"` on `ProductionRolesList` unless explicitly tested with variable-height wrapped `FlexLayout` rows.
- **XAML SourceGen & Compiled Bindings:** MAUI 11 compiles XAML with `SourceGen` by default. When adding or editing `x:DataType`, ensure nested `DataTemplate`s also declare `x:DataType` or explicit `Source={x:Reference ...}`.
- **Shell navigation:** `AppShell.BuildSections()` builds root sections in C# (`MainTabsPage` on Android; 4 `ShellContent` tabs on Windows); register push routes in `AppShell`.
- **Android / Windows feature parity:** When adding a feature, section, or entry point to `AnimeDetailsPage.xaml` (or another Android-only view), add the matching entry point to `Views/Desktop/DesktopAnimeDetailsPage.xaml` (or the corresponding Windows view) in the same change.
