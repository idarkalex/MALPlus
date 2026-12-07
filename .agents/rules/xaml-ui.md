---
trigger: glob
globs: "**/*.xaml, MALPlus/Controls/**/*.cs, MALPlus/Services/ThemeService.cs"
description: UI, XAML, theme tokens, font aliases, and custom control invariants for MAL+.
---

# MAL+ XAML & UI Rules

- **Theme tokens (`App.xaml` & `ThemeService.cs`):** Use `DynamicResource` for `EmBackground`, `EmSheet`, `EmBorder`, `EmBorderBrush`, `EmBackgroundBrush`, `EmSheetBrush`, `TabChipInactiveBg`, `TabChipInactiveText`. `ThemeService` supports 3 dark modes (`Dark`, AMOLED `Charcoal`, AMOLED `RealDark`); keep `BrushText` (`#FFFFFF`) and `EmAccent` (`#0066FF`) as `StaticResource` while only dark themes exist (do not mass-migrate them to `DynamicResource`).
- **Dialogs & action sheets:** Use `OptionsSheet` / `OptionsSheetHost` instead of `DisplayAlert` / `DisplayActionSheet`.
- **Font aliases (`MauiProgram.cs`):** Use `Inter`, `InterMedium`, `InterSemiBold`, `InterBold`, and `FontAwesome` (4.7). Do not invent `InterRegular` or Fluent icon font names.
- **CollectionView / Poster grids:** Keep `AnimePosterGrid` (`UseWinRowGrid` / `PosterRow` on Windows) and `AnimePosterCard`'s `PosterImage.Source = null` reset on URL change / `BindingContext` recycle (except when `IsStandalone = true`). In `StaffDetailsPage.xaml`, keep `ItemSizingStrategy="MeasureAllItems"` on `ProductionRolesList` unless explicitly tested with variable-height wrapped `FlexLayout` rows.
- **Compiled bindings:** `MALPlus.csproj` sets `_MauiForceXamlCForDebug=true`. When adding or editing `x:DataType`, ensure nested `DataTemplate`s also declare `x:DataType` or explicit `Source={x:Reference ...}`.
- **Shell navigation:** `AppShell.BuildSections()` builds root sections in C# due to MAUI 11 `ShellSection.Items` limitations; register push routes in `AppShell`.
