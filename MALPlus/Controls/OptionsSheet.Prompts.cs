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

    private Action _capturedBack;

    private void OnBackTapped(object sender, TappedEventArgs e)
    {
        _capturedBack?.Invoke();
    }

    public enum ActionButtonKind
    {
        Primary,
        Secondary,
        Destructive
    }

    public static Border CreateActionButton(string label, Action onTap, ActionButtonKind kind = ActionButtonKind.Primary)
    {
        var (bgColor, textColor, fontFamily) = kind switch
        {
            ActionButtonKind.Primary => (_colorUpdateOk, Colors.White, "InterSemiBold"),
            ActionButtonKind.Destructive => (Color.FromArgb("#24141E"), _colorDestructive, "InterSemiBold"),
            _ => (_colorUpdateCancel, _colorUpdateCancelText, "InterMedium")
        };

        var border = new Border
        {
            BackgroundColor = bgColor,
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
