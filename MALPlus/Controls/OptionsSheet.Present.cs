using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
    private void Present(string title, string subtitle, IEnumerable<OptionsSheetItem> items, bool compact,
        Action onBack, bool withClose = false, int columns = 1)
    {
        try
        {
            if (compact)
            {
                // One shape, one place. This used to be a second copy of ApplyCompactShape inline,
                // which is how the compact padding ended up surviving into the sheet: the else branch
                // below never reset it, so opening a prompt and then the overflow left the full sheet
                // wearing the card's padding.
                ApplyCompactShape();
                if (columns > 1)
                    Panel.WidthRequest = 356;
                Handle.IsVisible = false;
            }
            else
            {
                Panel.HorizontalOptions = LayoutOptions.Fill;
                Panel.VerticalOptions = LayoutOptions.End;
                Panel.WidthRequest = -1;
                // Top-only 1dp hairline via outer Border padding=(0,1,0,0) + InnerPanel fill,
                // so left, right and bottom edges are 100% flush with zero side/bottom stroke on Android & Windows.
                Panel.Margin = new Thickness(0);
                Panel.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(28, 28, 0, 0) };
                Panel.Padding = new Thickness(0, 1, 0, 0);
                Panel.BackgroundColor = _colorBorder;
                Panel.Stroke = Colors.Transparent;
                Panel.StrokeThickness = 0;
                if (InnerPanel != null)
                {
                    InnerPanel.Padding = new Thickness(0);
                    InnerPanel.BackgroundColor = _colorSheet;
                    InnerPanel.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(27, 27, 0, 0) };
                }
                Header.Margin = new Thickness(20, 6, 12, 10);
                ItemsHost.Padding = new Thickness(12, 0, 12, 12);
                RowsScroll.MaximumHeightRequest = 620;
                Handle.IsVisible = true;
                // The card collapses the handle's row rather than the handle, so the sheet has to give
                // that row its height back. Prompts and the overflow share this control.
                PanelGrid.RowDefinitions[0].Height = GridLength.Auto;
            }

            // The subtitle lives inside the header's own grid, so a panel carrying one has to show the header
            // even when there is no title to put in it. A confirm with only a message is exactly that,
            // and hiding the header there hid the message and left a panel of two buttons saying
            // nothing about what it was confirming. The close button is the third reason: it is the only
            // way out of a panel that carries no Cancel row, and it lives in the header too, so a panel
            // relying on it has to have one.
            var hasHeader = !string.IsNullOrWhiteSpace(title) ||
                            !string.IsNullOrWhiteSpace(subtitle) ||
                            onBack != null ||
                            withClose;
            Header.IsVisible = hasHeader;
            CloseButton.IsVisible = withClose;
            BackButton.IsVisible = onBack != null;
            _capturedBack = onBack;
            if (hasHeader)
            {
                TitleLabel.Text = title ?? "";
                TitleLabel.FontSize = 16;
            }
            if (string.IsNullOrWhiteSpace(subtitle))
            {
                SubtitleLabel.Text = "";
                SubtitleLabel.IsVisible = false;
                SubtitleLabel.MaxLines = 1;
                SubtitleLabel.LineBreakMode = LineBreakMode.TailTruncation;
            }
            else
            {
                SubtitleLabel.Text = subtitle;
                SubtitleLabel.IsVisible = true;
                SubtitleLabel.MaxLines = 6;
                SubtitleLabel.LineBreakMode = LineBreakMode.WordWrap;
            }

            ItemsHost.Clear();

            var itemList = items as IList<OptionsSheetItem> ?? (items?.ToList() ?? new List<OptionsSheetItem>());
            if (columns > 1)
            {
                var grid = new Grid
                {
                    ColumnSpacing = 8,
                    RowSpacing = 8,
                    Margin = new Thickness(0, 2, 0, 4)
                };
                for (int c = 0; c < columns; c++)
                    grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

                int totalRows = (itemList.Count + columns - 1) / columns;
                for (int r = 0; r < totalRows; r++)
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

                for (int i = 0; i < itemList.Count; i++)
                {
                    var tile = BuildGridTile(itemList[i]);
                    if (tile != null)
                    {
                        Grid.SetRow(tile, i / columns);
                        Grid.SetColumn(tile, i % columns);
                        grid.Add(tile);
                    }
                }
                ItemsHost.Add(grid);
            }
            else
            {
                foreach (var item in itemList)
                {
                    var row = BuildRow(item);
                    if (row != null)
                        ItemsHost.Add(row);
                }
            }

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS options sheet open failed: " + ex.Message);
        }
    }

    public void Dismiss()
    {
        if (!IsVisible)
            return;
        IsVisible = false;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    ///     One row.
    /// </summary>
    private View BuildGridTile(OptionsSheetItem item)
    {
        var isSelected = item.Value == "✓";
        var border = new Border
        {
            BackgroundColor = isSelected ? ThemeService.CurrentAccentSoft : ThemeService.CurrentSunkenBg,
            Stroke = new SolidColorBrush(isSelected ? ThemeService.CurrentAccent : _colorBorder),
            StrokeThickness = isSelected ? 1.5 : 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            Padding = new Thickness(10, 9),
            HeightRequest = 42
        };

        var grid = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };

        var label = new Label
        {
            Text = item.Label ?? string.Empty,
            FontFamily = isSelected ? "InterBold" : "InterSemiBold",
            FontSize = 12.5,
            TextColor = Colors.White,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        Grid.SetColumn(label, 0);
        grid.Add(label);

        if (item.SwatchPrimary != null || item.SwatchSecondary != null)
        {
            var swatches = new HorizontalStackLayout
            {
                Spacing = 4,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true
            };
            if (item.SwatchPrimary != null)
            {
                swatches.Add(new Border
                {
                    WidthRequest = 13,
                    HeightRequest = 13,
                    StrokeShape = new RoundRectangle { CornerRadius = 6.5 },
                    BackgroundColor = item.SwatchPrimary,
                    Stroke = new SolidColorBrush(Color.FromArgb("#40FFFFFF")),
                    StrokeThickness = 1,
                    Padding = new Thickness(0),
                    VerticalOptions = LayoutOptions.Center
                });
            }
            if (item.SwatchSecondary != null)
            {
                swatches.Add(new Border
                {
                    WidthRequest = 13,
                    HeightRequest = 13,
                    StrokeShape = new RoundRectangle { CornerRadius = 6.5 },
                    BackgroundColor = item.SwatchSecondary,
                    Stroke = new SolidColorBrush(Color.FromArgb("#40FFFFFF")),
                    StrokeThickness = 1,
                    Padding = new Thickness(0),
                    VerticalOptions = LayoutOptions.Center
                });
            }
            Grid.SetColumn(swatches, 1);
            grid.Add(swatches);
        }

        border.Content = grid;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Choose(item);
        border.GestureRecognizers.Add(tap);
        return border;
    }

    private View BuildRow(OptionsSheetItem item)
    {
        if (item.SecondaryItem != null)
        {
            var leftKind = item.Destructive ? ActionButtonKind.Destructive : ActionButtonKind.Secondary;
            var rightKind = item.SecondaryItem.Destructive ? ActionButtonKind.Destructive : ActionButtonKind.Primary;

            var left = CreateActionButton(item.Label, () => Choose(item), leftKind);
            var right = CreateActionButton(item.SecondaryItem.Label, () => Choose(item.SecondaryItem), rightKind);
            return CreateActionPair(left, right);
        }

        return BuildSingleRow(item);
    }

    private View BuildSingleRow(OptionsSheetItem item)
    {
        var label = item.Label ?? string.Empty;
        var description = item.Description;
        if (string.IsNullOrEmpty(description) && label.Contains(" — "))
        {
            var parts = label.Split(new[] { " — " }, 2, StringSplitOptions.None);
            if (parts.Length == 2 && parts[1].Length > 5)
            {
                label = parts[0].Trim();
                description = parts[1].Trim();
            }
        }
        var hasDesc = !string.IsNullOrWhiteSpace(description);
        var hasPreview = !string.IsNullOrWhiteSpace(item.PreviewUrl);
        var hasSwatch = item.SwatchPrimary != null;
        var hasLeading = hasPreview || hasSwatch || !string.IsNullOrWhiteSpace(item.Icon);

        var border = new Border
        {
            BackgroundColor = _colorSheet,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            Padding = new Thickness(12, hasPreview ? 6 : (hasDesc ? 8 : 0)),
            MinimumHeightRequest = hasPreview ? 56 : 40
        };
        if (!hasDesc && !hasPreview)
        {
            border.HeightRequest = 40;
        }

        var grid = new Grid
        {
            ColumnSpacing = 12
        };

        if (hasPreview)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

            var thumbBorder = new Border
            {
                WidthRequest = 76,
                HeightRequest = 46,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) },
                Stroke = new SolidColorBrush(Color.FromArgb("#33FFFFFF")),
                StrokeThickness = 1,
                BackgroundColor = Services.ThemeService.CurrentChipBg,
                Padding = new Thickness(0),
                VerticalOptions = LayoutOptions.Center
            };
            var thumbGrid = new Grid { IsClippedToBounds = true };
            thumbGrid.Add(new Image
            {
                Source = item.PreviewUrl,
                Aspect = Aspect.AspectFill,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                InputTransparent = true
            });
            thumbGrid.Add(new Border
            {
                BackgroundColor = Color.FromArgb("#99000000"),
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
                WidthRequest = 22,
                HeightRequest = 22,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true,
                Content = new Label
                {
                    Text = "▶",
                    TextColor = Colors.White,
                    FontSize = 9,
                    FontFamily = "InterBold",
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center
                }
            });
            thumbBorder.Content = thumbGrid;
            Grid.SetColumn(thumbBorder, 0);
            grid.Add(thumbBorder);
        }
        else if (hasSwatch)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

            var swatch = new Border
            {
                WidthRequest = 32,
                HeightRequest = 32,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                BackgroundColor = item.SwatchPrimary,
                Stroke = new SolidColorBrush(Color.FromArgb("#33FFFFFF")),
                StrokeThickness = 1,
                Padding = new Thickness(0),
                VerticalOptions = LayoutOptions.Center
            };
            if (item.SwatchSecondary != null)
            {
                swatch.Content = new BoxView
                {
                    Color = item.SwatchSecondary,
                    WidthRequest = 14,
                    HeightRequest = 14,
                    CornerRadius = 7,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    InputTransparent = true
                };
            }
            Grid.SetColumn(swatch, 0);
            grid.Add(swatch);
        }
        else if (hasLeading)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

            var chip = new Border
            {
                WidthRequest = 32,
                HeightRequest = 32,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                BackgroundColor = ChipTint(item),
                Padding = new Thickness(0),
                VerticalOptions = LayoutOptions.Center
            };
            chip.Content = new Image
            {
                Source = item.Icon,
                WidthRequest = 18,
                HeightRequest = 18,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true
            };
            Grid.SetColumn(chip, 0);
            grid.Add(chip);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        var textCol = hasLeading ? 1 : 0;
        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center
        };

        var titleLabel = new Label
        {
            Text = label,
            FontFamily = item.Destructive ? "InterSemiBold" : "InterMedium",
            FontSize = 14,
            TextColor = item.Destructive ? _colorDestructive : Colors.White,
            LineBreakMode = LineBreakMode.WordWrap,
            VerticalOptions = LayoutOptions.Center
        };
        textStack.Add(titleLabel);

        if (hasDesc)
        {
            var descLabel = new Label
            {
                Text = description,
                FontFamily = "Inter",
                FontSize = 11,
                TextColor = _colorMuted,
                LineBreakMode = LineBreakMode.WordWrap
            };
            textStack.Add(descLabel);
        }

        Grid.SetColumn(textStack, textCol);
        grid.Add(textStack);

        var endCol = hasLeading ? 2 : 1;
        if (!string.IsNullOrWhiteSpace(item.Value))
        {
            var isCheck = item.Value == "✓";
            var value = new Label
            {
                Text = item.Value,
                FontFamily = isCheck ? "InterBold" : "InterMedium",
                FontSize = isCheck ? 15 : 11,
                TextColor = isCheck ? Services.ThemeService.CurrentAccent : _colorMuted,
                VerticalOptions = LayoutOptions.Center
            };
            Grid.SetColumn(value, endCol);
            grid.Add(value);
        }
        else if (item.ShowChevron || (item.Submenu != null && !item.HideChevron))
        {
            var chevron = new Image
            {
                Source = "icon_chevron_right",
                WidthRequest = 18,
                HeightRequest = 18,
                Opacity = 0.5,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true
            };
            Grid.SetColumn(chevron, endCol);
            grid.Add(chevron);
        }

        border.Content = grid;

        var captured = item;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Choose(captured);
        border.GestureRecognizers.Add(tap);
        return border;
    }

    /// <summary>
    ///     The chip's own tint, which is how the mockup tells actions apart without leaning on the
    ///     label. Each family gets its own colour rather than one accent for everything.
    /// </summary>
    private static Color ChipTint(OptionsSheetItem item)
    {
        if (item.Destructive)
            return _chipTintDestructive;
        var icon = item.Icon ?? "";
        if (icon.Length == 0)
            return _chipTintDefault;
        if (_chipTintCache.TryGetValue(icon, out var cached))
            return cached;
        Color result;
        if (icon.Contains("forum", StringComparison.OrdinalIgnoreCase))
            result = _chipTintForum;
        else if (icon.Contains("video", StringComparison.OrdinalIgnoreCase) ||
            icon.Contains("play", StringComparison.OrdinalIgnoreCase))
            result = _chipTintVideo;
        else if (icon.Contains("tag", StringComparison.OrdinalIgnoreCase))
            result = _chipTintTag;
        else if (icon.Contains("note", StringComparison.OrdinalIgnoreCase))
            result = _chipTintNote;
        else if (icon.Contains("score", StringComparison.OrdinalIgnoreCase))
            result = _chipTintScore;
        else if (icon.Contains("episodes", StringComparison.OrdinalIgnoreCase) ||
            icon.Contains("watched", StringComparison.OrdinalIgnoreCase) ||
            icon.Contains("read", StringComparison.OrdinalIgnoreCase))
            result = _chipTintEpisodes;
        else if (icon.Contains("priority", StringComparison.OrdinalIgnoreCase))
            result = _chipTintPriority;
        else if (icon.Contains("status", StringComparison.OrdinalIgnoreCase) ||
            icon.Contains("list", StringComparison.OrdinalIgnoreCase))
            result = _chipTintStatus;
        else if (icon.Contains("browser", StringComparison.OrdinalIgnoreCase) ||
            icon.Contains("search", StringComparison.OrdinalIgnoreCase))
            result = _chipTintBrowser;
        else if (icon.Contains("copy", StringComparison.OrdinalIgnoreCase))
            result = _chipTintCopy;
        else
            result = _chipTintDefault;
        _chipTintCache[icon] = result;
        return result;
    }

    private void Choose(OptionsSheetItem item)
    {
        // A row that opens a submenu does not close the panel: the submenu replaces its contents, and
        // closing first left a blank sheet on screen for the length of the next frame.
        if (item.Submenu != null)
        {
            try
            {
                item.Submenu(this);
                return;
            }
            catch (Exception ex)
            {
                AppLog.Warn("OptionsSheet", "MALPLUS options submenu failed: " + ex.GetType().Name);
                Dismiss();
                return;
            }
        }

        // Marked before the panel closes, because Dismiss raises Closed and a host listening to both has to be
        // able to tell this close apart from one that came from the scrim or the back gesture. Without it
        // the dismissal looks like a cancellation and answers the caller before the row gets to run: every
        // prompt's commit row lost to its own cancel path, which is why typing a value and pressing Save
        // did nothing at all.
        ClosingByChoice = true;
        Dismiss();
        ClosingByChoice = false;
        try
        {
            if (item.Action != null)
            {
                item.Action();
            }
            else if (item.Command != null && item.Command.CanExecute(item.CommandParameter))
            {
                item.Command.Execute(item.CommandParameter);
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Info("MALPlus",
                $"MALPLUS sheet row FAILED '{item.Label}': {ex.GetType().Name}: {ex.Message}");
        }
        ItemChosen?.Invoke(this, item);
    }

    /// <summary>
    ///     True while the panel is closing because a row was chosen, rather than by scrim or back.
    /// </summary>
    /// <remarks>
    ///     Set only around the close that a row causes, and read from inside Closed, which fires before the
    ///     row's action does. A host treats a close with this set as answered and one without it as a
    ///     cancellation.
    /// </remarks>
    public bool ClosingByChoice { get; private set; }

    private void OnScrimTapped(object sender, TappedEventArgs e)
    {
        Dismiss();
    }

#if ANDROID
    private static void EnableVerticalScroll(Editor editor, bool stripNativeChrome = false)
    {
        void Setup(Android.Widget.EditText et)
        {
            if (stripNativeChrome)
            {
                et.Background = null;
                et.SetPadding(0, 0, 0, 0);
                et.Gravity = Android.Views.GravityFlags.Top | Android.Views.GravityFlags.Start;
            }
            et.VerticalScrollBarEnabled = true;
            et.OverScrollMode = Android.Views.OverScrollMode.Always;
            et.ScrollBarStyle = Android.Views.ScrollbarStyles.InsideInset;
            et.Touch += (s, e) =>
            {
                if (e.Event != null)
                {
                    switch (e.Event.ActionMasked)
                    {
                        case Android.Views.MotionEventActions.Down:
                        case Android.Views.MotionEventActions.Move:
                            et.Parent?.RequestDisallowInterceptTouchEvent(true);
                            break;
                        case Android.Views.MotionEventActions.Up:
                        case Android.Views.MotionEventActions.Cancel:
                            et.Parent?.RequestDisallowInterceptTouchEvent(false);
                            break;
                    }
                }
                e.Handled = false;
            };
        }

        if (editor.Handler?.PlatformView is Android.Widget.EditText nativeEt)
        {
            Setup(nativeEt);
        }
        else
        {
            editor.HandlerChanged += (s, e) =>
            {
                if (editor.Handler?.PlatformView is Android.Widget.EditText et)
                {
                    Setup(et);
                }
            };
        }
    }
#endif
}
