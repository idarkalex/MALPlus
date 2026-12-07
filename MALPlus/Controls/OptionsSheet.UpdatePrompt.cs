using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
    public void OpenUpdate(string title, string subtitle, string notes, string okLabel, string cancelLabel,
        Func<Action<double, string>, Task<bool>> onPerformUpdate = null,
        Action onConfirm = null,
        Action onCancel = null)
    {
        try
        {
            ApplyCompactShape();
            Panel.WidthRequest = 340;

            Header.IsVisible = true;
            CloseButton.IsVisible = true;
            TitleLabel.Text = title ?? "Update";
            TitleLabel.FontSize = 16;
            if (string.IsNullOrWhiteSpace(subtitle))
            {
                SubtitleLabel.Text = "";
                SubtitleLabel.IsVisible = false;
            }
            else
            {
                var cleanSub = subtitle;
                if (cleanSub.Contains(" - "))
                {
                    var subParts = cleanSub.Split(new[] { " - " }, 2, StringSplitOptions.None);
                    if (subParts.Length == 2 && string.Equals(subParts[0].Trim(), subParts[1].Trim(), StringComparison.OrdinalIgnoreCase))
                        cleanSub = subParts[0].Trim();
                }

                SubtitleLabel.Text = cleanSub;
                SubtitleLabel.IsVisible = true;
                SubtitleLabel.MaxLines = 4;
                SubtitleLabel.LineBreakMode = LineBreakMode.WordWrap;
            }

            ItemsHost.Clear();

            if (!string.IsNullOrWhiteSpace(notes))
            {
                var notesBorder = new Border
                {
                    BackgroundColor = _colorUpdateNotes,
                    Stroke = _colorUpdateStroke,
                    StrokeThickness = 1,
                    StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
                    Padding = new Thickness(14, 10),
                    Margin = new Thickness(0, 4, 0, 8),
                    MaximumHeightRequest = 360
                };

                var notesScroll = new ScrollView
                {
                    Content = BuildFormattedNotesView(notes)
                };
                notesBorder.Content = notesScroll;
                ItemsHost.Add(notesBorder);
            }

            Action performUpdateAction = () =>
            {
                if (onPerformUpdate != null)
                {
                    try
                    {
                        ItemsHost.Clear();
                        Header.IsVisible = true;
                        CloseButton.IsVisible = false;
                        BackButton.IsVisible = false;
                        TitleLabel.Text = title ?? "Updating MAL+";
                        SubtitleLabel.Text = "Downloading update package...";
                        SubtitleLabel.IsVisible = true;

                        var progressStack = new VerticalStackLayout
                        {
                            Spacing = 10,
                            Padding = new Thickness(4, 12, 4, 12),
                            HorizontalOptions = LayoutOptions.Fill
                        };

                        var spinner = new ActivityIndicator
                        {
                            IsRunning = true,
                            Color = _colorUpdateOk,
                            HeightRequest = 32,
                            WidthRequest = 32,
                            HorizontalOptions = LayoutOptions.Center
                        };

                        var progressBar = new ProgressBar
                        {
                            Progress = 0,
                            ProgressColor = _colorUpdateOk,
                            BackgroundColor = _colorUpdateCancel,
                            HeightRequest = 8,
                            HorizontalOptions = LayoutOptions.Fill
                        };

                        var statusLabel = new Label
                        {
                            Text = "Connecting to server...",
                            FontFamily = "InterMedium",
                            FontSize = 12,
                            TextColor = _colorUpdateCancelText,
                            HorizontalTextAlignment = TextAlignment.Center
                        };

                        progressStack.Add(spinner);
                        progressStack.Add(progressBar);
                        progressStack.Add(statusLabel);
                        ItemsHost.Add(progressStack);

                        Action<double, string> reportProgress = (fraction, status) =>
                        {
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                if (fraction >= 0)
                                    progressBar.Progress = Math.Clamp(fraction, 0.0, 1.0);
                                if (!string.IsNullOrWhiteSpace(status))
                                    statusLabel.Text = status;
                            });
                        };

                        Task.Run(async () =>
                        {
                            try
                            {
                                var success = await onPerformUpdate(reportProgress);
                                if (success)
                                {
                                    MainThread.BeginInvokeOnMainThread(() =>
                                    {
                                        ClosingByChoice = true;
                                        Dismiss();
                                        ClosingByChoice = false;
                                    });
                                }
                            }
                            catch (Exception ex)
                            {
                                MainThread.BeginInvokeOnMainThread(() =>
                                {
                                    spinner.IsRunning = false;
                                    spinner.IsVisible = false;
                                    progressBar.IsVisible = false;
                                    statusLabel.Text = $"Download failed: {ex.Message}";
                                    statusLabel.TextColor = _colorError;
                                    CloseButton.IsVisible = true;

                                    var closeBtn = CreateActionButton("Close", () => Dismiss(), ActionButtonKind.Secondary);
                                    closeBtn.Margin = new Thickness(0, 6, 0, 0);
                                    ItemsHost.Add(closeBtn);
                                });
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("OptionsSheet", "MALPLUS OpenUpdate download transition failed: " + ex.Message);
                    }
                }
                else
                {
                    ClosingByChoice = true;
                    Dismiss();
                    ClosingByChoice = false;
                    onConfirm?.Invoke();
                }
            };

            if (string.IsNullOrWhiteSpace(cancelLabel))
            {
                var singleBtn = CreateActionButton(okLabel ?? "OK", performUpdateAction, ActionButtonKind.Primary);
                singleBtn.Margin = new Thickness(0, 6, 0, 0);
                ItemsHost.Add(singleBtn);
            }
            else
            {
                var cancelButton = CreateActionButton(cancelLabel, () =>
                {
                    Dismiss();
                    onCancel?.Invoke();
                }, ActionButtonKind.Secondary);

                var okButton = CreateActionButton(okLabel ?? "OK", performUpdateAction, ActionButtonKind.Primary);
                if ((okLabel?.Length ?? 0) > 11 || cancelLabel.Length > 11)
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

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS OpenUpdate failed: " + ex.Message);
        }
    }

    private void ApplyCompactShape()
    {
        Panel.HorizontalOptions = LayoutOptions.Center;
        Panel.VerticalOptions = LayoutOptions.Center;
        Panel.WidthRequest = 330;
        Panel.Margin = new Thickness(16, 0);
        Panel.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20) };
        Panel.BackgroundColor = _colorSheet;
        if (InnerPanel != null)
        {
            InnerPanel.Padding = new Thickness(0);
            InnerPanel.BackgroundColor = Colors.Transparent;
            InnerPanel.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20) };
        }
        // A centred card carries its own breathing room: the sheet shape gets it from being flush to
        // the bottom of the screen, and the rows host below only ever padded its sides.
        //
        // These four numbers are the card's css, in one place, for every panel that uses this shape:
        // the confirms, the note and tag prompts, and everything raised through OptionsSheetHost.
        Panel.Padding = new Thickness(0, 14, 0, 12);
        ItemsHost.Padding = new Thickness(12, 0);
        Header.Margin = new Thickness(20, 0, 12, 8);
        Handle.IsVisible = false;

        // The header and everything in it hang from the top of the card rather than sitting wherever
        // the 32dp close button happens to land. Measured on a device with the header's own layout
        // untouched, the panel's border sat 45dp above the title, and cutting 10dp of padding only
        // took it to 35dp: the block was being centred in a header taller than the text in it, so
        // the empty band was above the title rather than beside it.
        Header.VerticalOptions = LayoutOptions.Start;
        TitleLabel.VerticalOptions = LayoutOptions.Start;
        SubtitleLabel.VerticalOptions = LayoutOptions.Start;
        CloseButton.VerticalOptions = LayoutOptions.Start;
        BackButton.VerticalOptions = LayoutOptions.Start;

        // The drag handle belongs to the sheet shape, and hiding the BoxView is not enough to take its
        // row with it. IsVisible=false, HeightRequest=0 and Margin=0 together all left the row 24dp
        // tall on a device: the uiautomator tree still reported it, occupying exactly the band that
        // was measured above the title. The row itself has to collapse, so it is the row's height
        // that goes, not the bar's.
        Handle.IsVisible = false;
        PanelGrid.RowDefinitions[0].Height = new GridLength(0);

        // A hairline so the card reads as a surface rather than as a slightly different patch of the
        // background. #29FFFFFF is the same weight the chips and the details action bar use; EmBorder
        // (#1E3A52) is the theme's own line and is too close to the fill to separate anything.
        Panel.Stroke = _colorBorder;
        Panel.StrokeThickness = 1;

        RowsScroll.MaximumHeightRequest = 520;
    }

    private static string CleanMarkdownLinks(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"\[([^\]]+)\]\([^\)]+\)",
            "$1");
    }

    private static View BuildFormattedNotesView(string rawNotes)
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 4,
            Padding = new Thickness(0, 2)
        };

        if (string.IsNullOrWhiteSpace(rawNotes))
            return stack;

        var lines = rawNotes.Replace("\r\n", "\n").Split('\n');
        bool isFirstSection = true;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.Trim();

            if (string.IsNullOrWhiteSpace(trimmed))
                continue;

            // Skip top-level release title (e.g. # MAL+ v0.7.6) as it's already in the header
            if (trimmed.StartsWith("# ") && !trimmed.StartsWith("## "))
                continue;

            // Section header: ## Section or ### Section
            if (trimmed.StartsWith("## ") || trimmed.StartsWith("### "))
            {
                var headerText = CleanMarkdownLinks(trimmed.TrimStart('#').Trim());
                var headerLabel = new Label
                {
                    Text = headerText,
                    FontFamily = "InterBold",
                    FontSize = 13,
                    TextColor = _colorUpdateOk,
                    Margin = new Thickness(0, isFirstSection ? 2 : 12, 0, 4)
                };
                stack.Add(headerLabel);
                isFirstSection = false;
                continue;
            }

            // Bullet points: - item or * item
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") ||
                trimmed.StartsWith("• ") || trimmed.StartsWith("  - ") || trimmed.StartsWith("    - "))
            {
                bool isSubBullet = line.StartsWith("  ") || line.StartsWith("\t");
                var bulletContent = trimmed;
                if (bulletContent.StartsWith("- ") || bulletContent.StartsWith("* ") || bulletContent.StartsWith("• "))
                    bulletContent = bulletContent.Substring(2).Trim();

                var label = new Label
                {
                    LineBreakMode = LineBreakMode.WordWrap,
                    Margin = new Thickness(isSubBullet ? 14 : 0, 2, 0, 3)
                };

                var fs = new FormattedString();
                fs.Spans.Add(new Span
                {
                    Text = isSubBullet ? "◦ " : "• ",
                    FontFamily = "InterBold",
                    FontSize = isSubBullet ? 11 : 12,
                    TextColor = isSubBullet ? _colorUpdateCancelText : _colorUpdateOk
                });

                // Parse **bold** portions
                var parts = bulletContent.Split(new[] { "**" }, StringSplitOptions.None);
                for (int i = 0; i < parts.Length; i++)
                {
                    var isBold = (i % 2 == 1);
                    var partText = CleanMarkdownLinks(parts[i]);
                    if (!string.IsNullOrEmpty(partText))
                    {
                        fs.Spans.Add(new Span
                        {
                            Text = partText,
                            FontFamily = isBold ? "InterSemiBold" : "Inter",
                            FontSize = 12,
                            TextColor = isBold ? Colors.White : _colorUpdateText
                        });
                    }
                }

                label.FormattedText = fs;
                stack.Add(label);
                continue;
            }

            // Plain paragraph
            var plainLabel = new Label
            {
                Text = CleanMarkdownLinks(trimmed.Replace("**", "")),
                FontFamily = "Inter",
                FontSize = 12,
                TextColor = _colorUpdateText,
                LineBreakMode = LineBreakMode.WordWrap,
                Margin = new Thickness(0, 2, 0, 3)
            };
            stack.Add(plainLabel);
        }

        return stack;
    }
}
