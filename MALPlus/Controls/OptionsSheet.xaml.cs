using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet : ContentView
{
    // ── Cached colours / shapes ──────────────────────────────────────────────
    // These are instantiated once and reused across every BuildRow() call.
    // Before this, Color.FromArgb() was called for EVERY row on EVERY menu open,
    // allocating dozens of short-lived objects per interaction and pressuring the GC.
    private static Color _colorSheet =>
        Application.Current?.Resources.TryGetValue("EmSheet", out var val) == true && val is Color c ? c : Color.FromArgb("#0A1F2E");
    private static readonly Color _colorDestructive  = Color.FromArgb("#F87171");
    private static Color _colorMuted =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveText", out var val) == true && val is Color c ? c : Color.FromArgb("#8FA8C0");
    private static readonly Color _colorBorder       = Color.FromArgb("#3DFFFFFF");
    private static readonly Color _colorBackChip     = Color.FromArgb("#1A94A3B8");
    private static readonly Color _colorNoteHint     = Color.FromArgb("#66FFFFFF");
    private static Color _colorConfirmOk    => Services.ThemeService.CurrentAccent;
    private static Color _colorConfirmBg => _colorSheet;
    private static Color _colorUpdateNotes => _colorSheet;
    private static Color _colorUpdateStroke =>
        Application.Current?.Resources.TryGetValue("EmBorder", out var val) == true && val is Color c ? c : Color.FromArgb("#1E3A52");
    private static readonly Color _colorUpdateText   = Color.FromArgb("#D4E4F7");
    private static Color _colorUpdateOk     => Services.ThemeService.CurrentAccent;
    private static Color _colorUpdateCancel =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveBg", out var val) == true && val is Color c ? c : Color.FromArgb("#141D2B");
    private static readonly Color _colorUpdateCancelText = Color.FromArgb("#8FA8C0");
    private static readonly Color _colorPromptBorder = Color.FromArgb("#1F94A3B8");
    private static readonly Color _colorError        = Color.FromArgb("#FF5555");

    // Chip tint cache: computed once per icon string rather than on every row build.
    private static readonly Dictionary<string, Color> _chipTintCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Color _chipTintForum     = Color.FromArgb("#1A60A5FA");
    private static readonly Color _chipTintVideo     = Color.FromArgb("#1AC084FC");
    private static readonly Color _chipTintTag       = Color.FromArgb("#1A2DD4BF");
    private static readonly Color _chipTintScore     = Color.FromArgb("#1AFBBF24");
    private static readonly Color _chipTintEpisodes  = Color.FromArgb("#1A818CF8");
    private static readonly Color _chipTintPriority  = Color.FromArgb("#1A38BDF8");
    private static readonly Color _chipTintStatus    = Color.FromArgb("#1A34D399");
    private static readonly Color _chipTintBrowser   = Color.FromArgb("#1A38BDF8");
    private static readonly Color _chipTintCopy      = Color.FromArgb("#1A94A3B8");
    private static readonly Color _chipTintDestructive = Color.FromArgb("#26F87171");
    private static readonly Color _chipTintDefault   = Color.FromArgb("#1A0066FF");
    private static readonly Color _chipTintNote      = Color.FromArgb("#1AF59E0B");
    // ── End cached colours / shapes ─────────────────────────────────────────
    /// <summary>Raised after a row is chosen, with that row.</summary>
    public event EventHandler<OptionsSheetItem> ItemChosen;

    /// <summary>Raised when the panel closes, whether by a row, the scrim or the back gesture.</summary>
    public event EventHandler Closed;

    /// <summary>True while the panel is on screen.</summary>
    public bool IsOpen => IsVisible;

    public OptionsSheet()
    {
        InitializeComponent();
    }

    /// <summary>
    ///     The full sheet, as the details overflow menu: anchored above the navigation, with a handle
    ///     and a title.
    /// </summary>
    public void Open(string title, string subtitle, IEnumerable<OptionsSheetItem> items)
        => Present(title, subtitle, items, compact: false, onBack: null);

    /// <summary>
    ///     The compact card, as a poster long press wants it: floating in the middle, no handle and no
    ///     title. The subtitle is dropped too, because on a grid the entry is right there under the
    ///     panel and naming it again is the biggest thing on a five row menu.
    /// </summary>
    public void OpenCompact(IEnumerable<OptionsSheetItem> items)
        => Present(null, null, items, compact: true, onBack: null);

    /// <summary>
    ///     A level below the compact card, reached by choosing "Set status", "Set score" or "Priority".
    ///     It keeps a back row because there is no other way out of it, and a small title so the level
    ///     is legible; a chevron that goes nowhere is worse than one that comes back.
    /// </summary>
    public void OpenSubmenu(string title, IEnumerable<OptionsSheetItem> items, Action onBack)
        => Present(title, null, items, compact: true, onBack: onBack);

    /// <summary>
    ///     The compact card carrying a line of explanation above the rows.
    /// </summary>
    /// <remarks>
    ///     Wanted by the random picker, whose one useful piece of feedback is the filter it is about to
    ///     apply: "Random anime" and the summary of what is being searched. The compact card had no
    ///     subtitle of its own even though the label to draw one already exists, because a poster long
    ///     press does not need it: the entry is right there under the panel.
    /// </remarks>
public void OpenCompactWithSubtitle(string title, string subtitle, IEnumerable<OptionsSheetItem> items,
        string cancelLabel = "Cancel")
    {
        // No Cancel row. This panel presents with a close button in its header, which is already the
        // way out, so the row underneath was a second control for the same thing on every card opened
        // this way. It read worst on the status picker, where it put a full row between the last
        // choice and the bottom edge of the screen.
        // cancelLabel is kept so the callers that still pass one keep compiling; it no longer draws
        // anything.
        Present(title, subtitle, items?.ToList() ?? new List<OptionsSheetItem>(),
            compact: true, onBack: null, withClose: true);
    }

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

    public void OpenSharePreview(Models.Models.Anime.ShareCardModel model, Action<string, bool, string> onShare, Action onCancel)
    {
        try
        {
            ApplyCompactShape();
            RowsScroll.MaximumHeightRequest = 640;

            Header.IsVisible = true;
            CloseButton.IsVisible = true;
            BackButton.IsVisible = false;
            TitleLabel.Text = "Share";
            TitleLabel.FontSize = 16;
            SubtitleLabel.Text = "";
            SubtitleLabel.IsVisible = false;

            // 1. Preview Card Container
            var spinner = new ActivityIndicator
            {
                IsRunning = true,
                IsVisible = true,
                Color = Services.ThemeService.CurrentAccent,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                WidthRequest = 32,
                HeightRequest = 32
            };

            var previewImage = new Image
            {
                Aspect = Aspect.AspectFit,
                IsVisible = false,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Fill
            };

            var previewCard = new Grid
            {
                HeightRequest = 260,
                HorizontalOptions = LayoutOptions.Fill,
                Margin = new Thickness(0, 2, 0, 8)
            };
            previewCard.Children.Add(spinner);
            previewCard.Children.Add(previewImage);

            string cardPath = null;
            _ = Task.Run(async () =>
            {
                try
                {
                    cardPath = await Services.ShareCardGenerator.GenerateCardAsync(model);
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        spinner.IsRunning = false;
                        spinner.IsVisible = false;
                        if (!string.IsNullOrEmpty(cardPath) && File.Exists(cardPath))
                        {
                            previewImage.Source = ImageSource.FromFile(cardPath);
                            previewImage.IsVisible = true;
                        }
                    });
                }
                catch (Exception ex)
                {
                    AppLog.Warn("OptionsSheet", "MALPLUS card generation preview failed: " + ex.Message);
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        spinner.IsRunning = false;
                        spinner.IsVisible = false;
                    });
                }
            });

            // 2. Message Editor
            var editor = new Editor
            {
                Text = model?.ShareText ?? string.Empty,
                Keyboard = Keyboard.Text,
                FontFamily = "InterMedium",
                FontSize = 13,
                TextColor = Colors.White,
                BackgroundColor = Colors.Transparent,
                VerticalTextAlignment = TextAlignment.Start,
                HeightRequest = 100,
                VerticalOptions = LayoutOptions.Fill
            };
#if ANDROID
            EnableVerticalScroll(editor, stripNativeChrome: true);
#endif

            var editorBorder = new Border
            {
                BackgroundColor = Color.FromArgb("#14FFFFFF"),
                Stroke = Color.FromArgb("#25FFFFFF"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
                Padding = new Thickness(12, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Content = editor
            };

            // 3. Checkbox Row: "Attach visual card" (default true)
            var checkBox = new CheckBox
            {
                IsChecked = true,
                Color = Services.ThemeService.CurrentAccent,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.End
            };

            var checkLabelStack = new VerticalStackLayout
            {
                Spacing = 1,
                VerticalOptions = LayoutOptions.Center
            };
            checkLabelStack.Children.Add(new Label
            {
                Text = "Attach visual card",
                FontFamily = "InterSemiBold",
                FontSize = 13,
                TextColor = Colors.White
            });
            checkLabelStack.Children.Add(new Label
            {
                Text = "Poster, progress & score image",
                FontFamily = "InterMedium",
                FontSize = 11,
                TextColor = Color.FromArgb("#8E9DAE")
            });

            var checkLeftStack = new HorizontalStackLayout
            {
                Spacing = 8,
                VerticalOptions = LayoutOptions.Center
            };
            checkLeftStack.Children.Add(new Image
            {
                Source = "icon_share",
                WidthRequest = 18,
                HeightRequest = 18,
                VerticalOptions = LayoutOptions.Center
            });
            checkLeftStack.Children.Add(checkLabelStack);

            var checkGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new ColumnDefinition { Width = GridLength.Star },
                    new ColumnDefinition { Width = GridLength.Auto }
                },
                Padding = new Thickness(4, 2, 4, 8),
                VerticalOptions = LayoutOptions.Center
            };
            checkGrid.Children.Add(checkLeftStack);
            Grid.SetColumn(checkLeftStack, 0);
            checkGrid.Children.Add(checkBox);
            Grid.SetColumn(checkBox, 1);

            // Tapping anywhere on the row toggles the checkbox
            var checkTap = new TapGestureRecognizer();
            checkTap.Tapped += (s, e) => checkBox.IsChecked = !checkBox.IsChecked;
            checkGrid.GestureRecognizers.Add(checkTap);

            // 4. Buttons
            var cancelBtn = CreateActionButton("Cancel", () =>
            {
                Dismiss();
                onCancel?.Invoke();
            }, ActionButtonKind.Secondary);

            var shareBtn = CreateActionButton("Share", () =>
            {
                var text = editor.Text;
                var attach = checkBox.IsChecked;
                ClosingByChoice = true;
                Dismiss();
                ClosingByChoice = false;
                onShare?.Invoke(text, attach, cardPath);
            }, ActionButtonKind.Primary);

            var actionPair = CreateActionPair(cancelBtn, shareBtn);

            ItemsHost.Clear();
            ItemsHost.Add(previewCard);
            ItemsHost.Add(editorBorder);
            ItemsHost.Add(checkGrid);
            ItemsHost.Add(actionPair);

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS OpenSharePreview failed: " + ex.Message);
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
