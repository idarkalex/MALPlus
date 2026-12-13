using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
    /// <summary>
    ///     The compact card with a line of explanation, for a list of options that needs one.
    /// </summary>
    /// <remarks>
    ///     The same card as everything else, with the rows replaced by a field and a commit row. An empty
    ///     field is a real answer and is handed over as such, which is why this takes two callbacks
    ///     rather than coming back through <see cref="Closed"/>: that one cannot tell a commit from a
    ///     cancellation.
    /// </remarks>
    public void OpenPrompt(string title, string subtitle, string initial, string hint, int maxLength,
        bool withClose, Action<string> onSave, Action onCancel, bool multiline = false,
        Keyboard? keyboard = null, bool closeOnSave = true)
    {
        try
        {
            ApplyCompactShape();

            var hasHeader = !string.IsNullOrWhiteSpace(title) ||
                            !string.IsNullOrWhiteSpace(subtitle) ||
                            withClose;
            Header.IsVisible = hasHeader;
            CloseButton.IsVisible = withClose;
            TitleLabel.Text = title ?? "";
            TitleLabel.FontSize = string.IsNullOrWhiteSpace(subtitle) ? 16 : 15;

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

            View field;
            if (multiline)
            {
                // A note is paragraphs, not a score. The single line Entry this shares with the
                // other prompts is 48dp tall with a numeric keyboard, which is unusable for one and
                // hides all but the first line of what was written.
                var multilineEditor = new Editor
                {
                    Text = initial ?? string.Empty,
                    Keyboard = Keyboard.Text,
                    MaxLength = maxLength,
                    FontFamily = "InterMedium",
                    FontSize = 15,
                    TextColor = Colors.White,
                    Placeholder = hint ?? string.Empty,
                    PlaceholderColor = _colorNoteHint,
                    BackgroundColor = Colors.Transparent,
                    HeightRequest = 150,
                    VerticalOptions = LayoutOptions.Fill
                };
#if ANDROID
                EnableVerticalScroll(multilineEditor);
#endif
                field = multilineEditor;
            }
            else
            {
                field = new Entry
                {
                    Text = initial ?? string.Empty,
                    // Numeric is the default because every caller that used to reach here wanted it.
                    // A text field that opens a numeric keyboard silently swallows every letter
                    // typed into it, which is how the tag prompt looked broken rather than wrong.
                    Keyboard = keyboard ?? Keyboard.Numeric,
                    MaxLength = maxLength,
                    FontFamily = "InterMedium",
                    FontSize = 15,
                    TextColor = Colors.White,
                    Placeholder = hint ?? string.Empty,
                    PlaceholderColor = _colorNoteHint,
                    BackgroundColor = Colors.Transparent,
                    ClearButtonVisibility = ClearButtonVisibility.Never,
                    VerticalTextAlignment = TextAlignment.Center,
                    VerticalOptions = LayoutOptions.Center
                };
            }

            var entry = new Border
            {
                BackgroundColor = _colorSheet,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(14, multiline ? 10 : 0),
                HeightRequest = multiline ? 150 : 48,
                Stroke = _colorPromptBorder,
                StrokeThickness = 1,
                Margin = new Thickness(0, 4, 0, 8),
                VerticalOptions = LayoutOptions.Center
            };
            entry.Content = field;

            ItemsHost.Clear();
            ItemsHost.Add(entry);

            var capturedSave = onSave;
            // The field is a View because it is either an Entry or an Editor, and View has no Text.
            // Read through whichever one it turned out to be at the moment the row is tapped, which
            // is also when the answer is decided.
            Func<string> readField = () => field switch
            {
                Editor editor => editor.Text,
                Entry entryControl => entryControl.Text,
                _ => string.Empty
            };
            var capturedCancel = onCancel;
            if (closeOnSave)
            {
                var saveButton = CreateActionButton("Save", () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    capturedSave(readField());
                }, ActionButtonKind.Primary);
                saveButton.Margin = new Thickness(0, 2, 0, 4);
                ItemsHost.Add(saveButton);
            }
            else
            {
                if (capturedCancel != null)
                {
                    var cancelBtn = CreateActionButton("Cancel", () =>
                    {
                        capturedCancel();
                    }, ActionButtonKind.Secondary);
                    var saveBtn = CreateActionButton("Save", () =>
                    {
                        capturedSave?.Invoke(readField());
                    }, ActionButtonKind.Primary);
                    ItemsHost.Add(CreateActionPair(cancelBtn, saveBtn));
                }
                else
                {
                    var saveBtn = CreateActionButton("Save", () =>
                    {
                        capturedSave?.Invoke(readField());
                    }, ActionButtonKind.Primary);
                    saveBtn.Margin = new Thickness(0, 2, 0, 4);
                    ItemsHost.Add(saveBtn);
                }
            }

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS options sheet prompt failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     A calendar date picker in the same compact card as <see cref="OpenPrompt"/>,
    ///     for answers that are dates. Replaces the old free-text prompt for start/finish
    ///     dates: its numeric keyboard swallowed the "-" separator, so no typed value
    ///     (not even "20261212") ever parsed (issue #17). A custom themed month grid
    ///     is used instead of the native DatePicker dialog, whose buttons render in
    ///     the activity theme's dark defaults on Android (near-invisible OK/Cancel).
    /// </summary>
    public void OpenDatePicker(string title, string subtitle, DateTime initial,
        Action<DateTime> onSave, Action onCancel)
    {
        try
        {
            ApplyCompactShape();

            var hasHeader = !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(subtitle);
            Header.IsVisible = hasHeader;
            CloseButton.IsVisible = false;
            TitleLabel.Text = title ?? "";
            TitleLabel.FontSize = string.IsNullOrWhiteSpace(subtitle) ? 16 : 15;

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

            // Custom themed month calendar instead of the native DatePicker
            // dialog: the platform dialog's buttons render in the activity
            // theme's dark defaults on Android (near-invisible OK/Cancel),
            // while this grid uses the app's own colours on both platforms.
            var selectedDate = initial.Date;
            var displayedMonth = new DateTime(selectedDate.Year, selectedDate.Month, 1);
            var minDate = new DateTime(1900, 1, 1);
            var maxDate = new DateTime(2100, 12, 31);
            var weekStart = MALPlus.XShared.Utils.Settings.CalendarSwitchMonSun
                ? DayOfWeek.Monday
                : DayOfWeek.Sunday;
            var accent = Services.ThemeService.CurrentAccent;
            var textColor = Colors.White;
            try
            {
                if (Application.Current?.Resources.TryGetValue("BrushText", out var brushObj) == true &&
                    brushObj is Color brushColor)
                    textColor = brushColor;
            }
            catch { }

            // Opaque background is load-bearing: with a transparent host the
            // unselected day cells let taps fall through to the scrim behind
            // the panel, whose recognizer dismisses the sheet on any date tap.
            // Cells are Buttons (not Border+recognizer): on Android only a
            // Button reliably consumes the tap in its bounds.
            var calendarHost = new Grid { Margin = new Thickness(0, 4, 0, 8), BackgroundColor = _colorSheet };
            var showingMonths = false;

            Button NavButton(string text, Action onTap)
            {
                var btn = new Button
                {
                    Text = text,
                    FontSize = 20,
                    TextColor = textColor,
                    BackgroundColor = Colors.Transparent,
                    BorderWidth = 0,
                    Padding = 0,
                    WidthRequest = 44,
                    HeightRequest = 36,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center
                };
                btn.Clicked += (_, _) => onTap();
                return btn;
            }

            void RebuildCalendar()
            {
                calendarHost.Children.Clear();
                calendarHost.RowDefinitions.Clear();
                calendarHost.ColumnDefinitions.Clear();
                for (int c = 0; c < 7; c++)
                    calendarHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                calendarHost.RowDefinitions.Add(new RowDefinition { Height = 36 });

                if (showingMonths)
                {
                    // Month/year picker on a 4-column grid: arrows step the year,
                    // cells pick the month.
                    calendarHost.ColumnDefinitions.Clear();
                    for (int c = 0; c < 4; c++)
                        calendarHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var yearLabel = new Label
                    {
                        Text = displayedMonth.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        FontFamily = "InterSemiBold",
                        FontSize = 16,
                        TextColor = textColor,
                        HorizontalTextAlignment = TextAlignment.Center,
                        VerticalTextAlignment = TextAlignment.Center
                    };
                    Grid.SetRow(yearLabel, 0); Grid.SetColumn(yearLabel, 1); Grid.SetColumnSpan(yearLabel, 2);
                    calendarHost.Add(yearLabel);

                    var prevYear = NavButton("‹", () =>
                    {
                        var target = displayedMonth.AddYears(-1);
                        if (target >= minDate) { displayedMonth = target; RebuildCalendar(); }
                    });
                    Grid.SetRow(prevYear, 0); Grid.SetColumn(prevYear, 0);
                    calendarHost.Add(prevYear);

                    var nextYear = NavButton("›", () =>
                    {
                        var target = displayedMonth.AddYears(1);
                        if (target <= maxDate) { displayedMonth = target; RebuildCalendar(); }
                    });
                    Grid.SetRow(nextYear, 0); Grid.SetColumn(nextYear, 3);
                    calendarHost.Add(nextYear);

                    for (int r = 0; r < 3; r++)
                        calendarHost.RowDefinitions.Add(new RowDefinition { Height = 44 });

                    for (int m = 1; m <= 12; m++)
                    {
                        var month = m;
                        var isCurrent = displayedMonth.Month == month;
                        var cell = new Button
                        {
                            Text = new DateTime(2000, month, 1).ToString("MMM", System.Globalization.CultureInfo.CurrentCulture),
                            FontFamily = isCurrent ? "InterBold" : "InterMedium",
                            FontSize = 14,
                            TextColor = isCurrent ? Colors.White : textColor,
                            BackgroundColor = isCurrent ? accent : Colors.Transparent,
                            BorderWidth = 0,
                            CornerRadius = 12,
                            Padding = 0,
                            Margin = new Thickness(3),
                            HorizontalOptions = LayoutOptions.Fill,
                            VerticalOptions = LayoutOptions.Fill
                        };
                        cell.Clicked += (_, _) =>
                        {
                            displayedMonth = new DateTime(displayedMonth.Year, month, 1);
                            showingMonths = false;
                            RebuildCalendar();
                        };
                        Grid.SetRow(cell, 1 + (month - 1) / 4);
                        Grid.SetColumn(cell, (month - 1) % 4);
                        calendarHost.Add(cell);
                    }
                    return;
                }

                calendarHost.RowDefinitions.Add(new RowDefinition { Height = 24 });
                for (int r = 0; r < 6; r++)
                    calendarHost.RowDefinitions.Add(new RowDefinition { Height = 40 });

                // Month navigation row. Tapping the month label opens the
                // month/year picker (stepping month-by-month across years is
                // unusable for dates a few years back).
                var prevBtn = NavButton("‹", () =>
                {
                    var target = displayedMonth.AddMonths(-1);
                    if (target >= minDate) { displayedMonth = target; RebuildCalendar(); }
                });
                Grid.SetRow(prevBtn, 0); Grid.SetColumn(prevBtn, 0);
                calendarHost.Add(prevBtn);

                var monthLabel = new Button
                {
                    Text = displayedMonth.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture),
                    FontFamily = "InterSemiBold",
                    FontSize = 15,
                    TextColor = textColor,
                    BackgroundColor = Colors.Transparent,
                    BorderWidth = 0,
                    Padding = 0,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill
                };
                monthLabel.Clicked += (_, _) =>
                {
                    showingMonths = true;
                    RebuildCalendar();
                };
                Grid.SetRow(monthLabel, 0); Grid.SetColumn(monthLabel, 1); Grid.SetColumnSpan(monthLabel, 5);
                calendarHost.Add(monthLabel);

                var nextBtn = NavButton("›", () =>
                {
                    var target = displayedMonth.AddMonths(1);
                    if (target <= maxDate) { displayedMonth = target; RebuildCalendar(); }
                });
                Grid.SetRow(nextBtn, 0); Grid.SetColumn(nextBtn, 6);
                calendarHost.Add(nextBtn);

                // Weekday header.
                var startDow = (int)weekStart;
                for (int c = 0; c < 7; c++)
                {
                    var dow = (DayOfWeek)((startDow + c) % 7);
                    var name = dow.ToString();
                    var header = new Label
                    {
                        Text = name.Length >= 2 ? name.Substring(0, 2) : name,
                        FontFamily = "InterSemiBold",
                        FontSize = 11,
                        TextColor = _colorNoteHint,
                        HorizontalTextAlignment = TextAlignment.Center,
                        VerticalTextAlignment = TextAlignment.Center
                    };
                    Grid.SetRow(header, 1); Grid.SetColumn(header, c);
                    calendarHost.Add(header);
                }

                // Day cells.
                var firstOfMonth = displayedMonth;
                var lead = ((int)firstOfMonth.DayOfWeek - startDow + 7) % 7;
                var gridStart = firstOfMonth.AddDays(-lead);
                var today = DateTime.Today;
                for (int i = 0; i < 42; i++)
                {
                    var date = gridStart.AddDays(i);
                    var row = 2 + i / 7;
                    var col = i % 7;
                    var isSelected = date.Date == selectedDate.Date;
                    var isToday = date.Date == today;
                    var inMonth = date.Month == displayedMonth.Month;
                    var captured = date.Date;

                    var cell = new Button
                    {
                        Text = date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        FontFamily = isSelected ? "InterBold" : "InterMedium",
                        FontSize = 14,
                        TextColor = isSelected ? Colors.White : (inMonth ? textColor : _colorNoteHint),
                        BackgroundColor = isSelected ? accent : Colors.Transparent,
                        BorderColor = isToday && !isSelected ? accent : Colors.Transparent,
                        BorderWidth = 1.5,
                        CornerRadius = 20,
                        Padding = 0,
                        WidthRequest = 40,
                        HeightRequest = 40,
                        HorizontalOptions = LayoutOptions.Center,
                        VerticalOptions = LayoutOptions.Center
                    };
                    cell.Clicked += (_, _) =>
                    {
                        if (captured < minDate || captured > maxDate)
                            return;
                        selectedDate = captured;
                        if (captured.Month != displayedMonth.Month)
                            displayedMonth = new DateTime(captured.Year, captured.Month, 1);
                        RebuildCalendar();
                    };
                    Grid.SetRow(cell, row); Grid.SetColumn(cell, col);
                    calendarHost.Add(cell);
                }
            }

            RebuildCalendar();

            var entry = new Border
            {
                BackgroundColor = _colorSheet,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(10, 8),
                Stroke = _colorPromptBorder,
                StrokeThickness = 1,
                Margin = new Thickness(0, 4, 0, 8),
                VerticalOptions = LayoutOptions.Center
            };
            entry.Content = calendarHost;

            ItemsHost.Clear();
            ItemsHost.Add(entry);

            var capturedSave = onSave;
            var capturedCancel = onCancel;
            var cancelBtn = CreateActionButton("Cancel", () =>
            {
                capturedCancel?.Invoke();
            }, ActionButtonKind.Secondary);
            var saveBtn = CreateActionButton("Save", () =>
            {
                var picked = selectedDate;
                AppLog.Info("OptionsSheet", $"date-picker save {picked:yyyy-MM-dd}");
                ClosingByChoice = true;
                Dismiss();
                ClosingByChoice = false;
                capturedSave?.Invoke(picked);
            }, ActionButtonKind.Primary);
            ItemsHost.Add(CreateActionPair(cancelBtn, saveBtn));

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS options sheet date picker failed: " + ex.Message);
        }
    }

    private Action _capturedBack;

    private void OnBackTapped(object sender, TappedEventArgs e)
    {
        _capturedBack?.Invoke();
    }

    public enum ActionButtonKind
    {
        Primary,
        Secondary,
        Ghost,
        Destructive
    }

    public static Border CreateActionButton(string label, Action onTap, ActionButtonKind kind = ActionButtonKind.Primary)
    {
        // Secondary (Cancel / Maybe later): theme surface with a border and
        // primary text — the previous fixed #8FA8C0 text washed out on the
        // sheet in both light and dark themes. Ghost (No thanks): no surface,
        // muted text. Red stays reserved for Destructive.
        var (bgColor, textColor, fontFamily) = kind switch
        {
            ActionButtonKind.Primary => (_colorUpdateOk, Colors.White, "InterSemiBold"),
            ActionButtonKind.Destructive => (Color.FromArgb("#24141E"), _colorDestructive, "InterSemiBold"),
            ActionButtonKind.Ghost => (Colors.Transparent, _colorMuted, "InterMedium"),
            _ => (_colorUpdateCancel, ResourceColor("EmText", _colorUpdateText), "InterMedium")
        };

        var (strokeColor, strokeThickness) = kind switch
        {
            ActionButtonKind.Secondary => (ResourceColor("EmBorder", _colorBorder), 1d),
            ActionButtonKind.Destructive => (_colorDestructive.WithAlpha(0.35f), 1d),
            _ => (Colors.Transparent, 0d)
        };

        var border = new Border
        {
            BackgroundColor = bgColor,
            Stroke = strokeColor,
            StrokeThickness = strokeThickness,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            Padding = new Thickness(10, 0),
            HeightRequest = 44,
            HorizontalOptions = LayoutOptions.Fill
        };

        border.Content = new Label
        {
            Text = label,
            FontFamily = fontFamily,
            FontSize = 14,
            TextColor = textColor,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
            InputTransparent = true
        };

        if (onTap != null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onTap();
            border.GestureRecognizers.Add(tap);
        }

        return border;
    }

    public static Grid CreateActionPair(View left, View right)
    {
        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = new ColumnDefinitionCollection { new("*"), new("*") },
            Margin = new Thickness(0, 6, 0, 0)
        };
        Microsoft.Maui.Controls.Grid.SetColumn(left, 0);
        Microsoft.Maui.Controls.Grid.SetColumn(right, 1);
        row.Add(left);
        row.Add(right);
        return row;
    }

    /// <summary>
    ///     A question with two answers, arranged either side-by-side or stacked vertically when labels are long.
    /// </summary>
    public void OpenConfirm(string title, string subtitle, string okLabel, string cancelLabel,
        bool destructive = false, Action onConfirm = null, Action onCancel = null)
    {
        try
        {
            ApplyCompactShape();
            Panel.WidthRequest = 330;

            var hasCancel = !string.IsNullOrWhiteSpace(cancelLabel);

            Header.IsVisible = true;
            CloseButton.IsVisible = !hasCancel;
            BackButton.IsVisible = false;
            TitleLabel.Text = title ?? "";
            TitleLabel.FontSize = string.IsNullOrWhiteSpace(subtitle) ? 16 : 15;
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
                SubtitleLabel.MaxLines = 8;
                SubtitleLabel.LineBreakMode = LineBreakMode.WordWrap;
            }

            var capturedConfirm = onConfirm;
            var capturedCancel = onCancel;

            ItemsHost.Clear();

            var okText = okLabel ?? "OK";
            if (hasCancel)
            {
                var isLong = okText.Length > 11 || cancelLabel.Length > 11;

                var cancelButton = CreateActionButton(cancelLabel, () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    capturedCancel?.Invoke();
                }, ActionButtonKind.Secondary);
                var okButton = CreateActionButton(okText, () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    capturedConfirm?.Invoke();
                }, destructive ? ActionButtonKind.Destructive : ActionButtonKind.Primary);

                if (isLong)
                {
                    okButton.Margin = new Thickness(0, 10, 0, 0);
                    cancelButton.Margin = new Thickness(0, 8, 0, 0);
                    ItemsHost.Add(okButton);
                    ItemsHost.Add(cancelButton);
                }
                else
                {
                    ItemsHost.Add(CreateActionPair(cancelButton, okButton));
                }
            }
            else
            {
                var okButton = CreateActionButton(okText, () =>
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    capturedConfirm?.Invoke();
                }, destructive ? ActionButtonKind.Destructive : ActionButtonKind.Primary);
                okButton.Margin = new Thickness(0, 6, 0, 0);
                ItemsHost.Add(okButton);
            }

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS options sheet confirm failed: " + ex.Message);
        }
    }
}
