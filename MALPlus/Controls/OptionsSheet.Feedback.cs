using System.Collections.Generic;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Storage;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
    /// <summary>
    ///     Feedback composer: a multiline field with optional photo/video
    ///     attachments (max 3, 5 MB each after recompression) and two exits —
    ///     send it from inside the app (the only path that carries the
    ///     attachments) or hand the same text to the device mail app.
    ///     Neither button dismisses the sheet itself; the host owns the page
    ///     lifecycle and pops it from the callbacks, like the GitHub prompt.
    /// </summary>
    public void OpenFeedback(string subtitle,
        Action<string, IReadOnlyList<FeedbackAttachment>> onSendDirect,
        Action<string> onSendEmail)
    {
        try
        {
            ApplyCompactShape();

            Header.IsVisible = true;
            CloseButton.IsVisible = true;
            TitleLabel.Text = "Feedback";
            TitleLabel.FontSize = 15;

            if (string.IsNullOrWhiteSpace(subtitle))
            {
                SubtitleLabel.Text = "";
                SubtitleLabel.IsVisible = false;
            }
            else
            {
                SubtitleLabel.Text = subtitle;
                SubtitleLabel.IsVisible = true;
                SubtitleLabel.MaxLines = 3;
                SubtitleLabel.LineBreakMode = LineBreakMode.WordWrap;
            }

            var editor = new Editor
            {
                Text = string.Empty,
                Keyboard = Keyboard.Text,
                MaxLength = 4000,
                FontFamily = "InterMedium",
                FontSize = 15,
                TextColor = Colors.White,
                Placeholder = "Tell us what's on your mind — bugs, ideas, anything…",
                PlaceholderColor = _colorNoteHint,
                BackgroundColor = Colors.Transparent,
                HeightRequest = 150,
                VerticalOptions = LayoutOptions.Fill
            };
#if ANDROID
            EnableVerticalScroll(editor);
#endif

            var entry = new Border
            {
                BackgroundColor = _colorSheet,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                Padding = new Thickness(14, 10),
                HeightRequest = 150,
                Stroke = _colorPromptBorder,
                StrokeThickness = 1,
                Margin = new Thickness(0, 4, 0, 8),
                VerticalOptions = LayoutOptions.Center
            };
            entry.Content = editor;

            var attachments = new List<FeedbackAttachment>();
            string lastError = null;

            var chipsHost = new VerticalStackLayout
            {
                Spacing = 6,
                Margin = new Thickness(0, 0, 0, 2)
            };

            var countLabel = new Label
            {
                FontFamily = "Inter",
                FontSize = 12,
                TextColor = _colorNoteHint,
                VerticalOptions = LayoutOptions.Center
            };

            var noteLabel = new Label
            {
                FontFamily = "Inter",
                FontSize = 11,
                IsVisible = false,
                Margin = new Thickness(2, 0, 0, 4)
            };

            void RefreshAttachments()
            {
                chipsHost.Children.Clear();
                for (var i = 0; i < attachments.Count; i++)
                {
                    var index = i;
                    var attachment = attachments[index];
                    var chip = new Border
                    {
                        BackgroundColor = _colorSheet,
                        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                        Stroke = _colorPromptBorder,
                        StrokeThickness = 1,
                        Padding = new Thickness(8, 4)
                    };

                    var row = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
                    if (attachment.IsImage && !string.IsNullOrWhiteSpace(attachment.ThumbnailPath))
                    {
                        row.Add(new Image
                        {
                            Source = ImageSource.FromFile(attachment.ThumbnailPath),
                            Aspect = Aspect.AspectFill,
                            WidthRequest = 24,
                            HeightRequest = 24,
                            VerticalOptions = LayoutOptions.Center
                        });
                    }
                    else
                    {
                        row.Add(new Label
                        {
                            Text = attachment.IsImage ? "\uf03e" : "\uf008",
                            FontFamily = "FontAwesome",
                            FontSize = 12,
                            TextColor = _colorNoteHint,
                            VerticalOptions = LayoutOptions.Center
                        });
                    }

                    row.Add(new Label
                    {
                        Text = attachment.FileName,
                        FontFamily = "Inter",
                        FontSize = 12,
                        TextColor = Colors.White,
                        MaxLines = 1,
                        LineBreakMode = LineBreakMode.TailTruncation,
                        HorizontalOptions = LayoutOptions.FillAndExpand,
                        VerticalOptions = LayoutOptions.Center
                    });

                    var removeLabel = new Label
                    {
                        Text = "✕",
                        FontFamily = "InterSemiBold",
                        FontSize = 12,
                        TextColor = _colorNoteHint,
                        VerticalOptions = LayoutOptions.Center
                    };
                    var removeTap = new TapGestureRecognizer();
                    removeTap.Tapped += (_, _) =>
                    {
                        if (index < attachments.Count)
                        {
                            attachments.RemoveAt(index);
                            lastError = null;
                            RefreshAttachments();
                        }
                    };
                    removeLabel.GestureRecognizers.Add(removeTap);
                    row.Add(removeLabel);

                    chip.Content = row;
                    chipsHost.Children.Add(chip);
                }

                countLabel.Text = $"{attachments.Count}/{GitHubStarService.FeedbackMaxAttachments}";
                if (!string.IsNullOrEmpty(lastError))
                {
                    noteLabel.Text = lastError;
                    noteLabel.TextColor = _colorDestructive;
                    noteLabel.IsVisible = true;
                }
                else if (attachments.Count > 0)
                {
                    noteLabel.Text = "Attachments go only with Send, not by email.";
                    noteLabel.TextColor = _colorNoteHint;
                    noteLabel.IsVisible = true;
                }
                else
                {
                    noteLabel.IsVisible = false;
                }
            }

            async void PickAttachments()
            {
                try
                {
                    var results = await FilePicker.Default.PickMultipleAsync(new PickOptions
                    {
                        PickerTitle = "Attach photos or videos",
                        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                        {
                            { DevicePlatform.Android, new[] { "image/*", "video/*" } },
                            { DevicePlatform.WinUI, new[] { "*.jpg", "*.jpeg", "*.png", "*.gif", "*.webp", "*.heic", "*.mp4", "*.mov", "*.3gp", "*.webm" } },
                            { DevicePlatform.iOS, new[] { "public.image", "public.movie" } },
                        })
                    });
                    if (results == null || !results.Any())
                        return;

                    foreach (var file in results)
                    {
                        if (attachments.Count >= GitHubStarService.FeedbackMaxAttachments)
                        {
                            lastError = $"Maximum {GitHubStarService.FeedbackMaxAttachments} attachments.";
                            break;
                        }

                        var (attachment, error) = await GitHubStarService.CreateAttachmentAsync(file);
                        if (attachment != null)
                        {
                            attachments.Add(attachment);
                            lastError = null;
                        }
                        else
                        {
                            lastError = error;
                        }
                    }

                    RefreshAttachments();
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    RefreshAttachments();
                }
            }

            var attachPill = new Border
            {
                BackgroundColor = _colorUpdateCancel,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(16) },
                Stroke = _colorPromptBorder,
                StrokeThickness = 1,
                Padding = new Thickness(12, 0),
                HeightRequest = 32,
                VerticalOptions = LayoutOptions.Center
            };
            var attachRow = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true
            };
            attachRow.Add(new Label
            {
                Text = "\uf0c6",
                FontFamily = "FontAwesome",
                FontSize = 12,
                TextColor = _colorUpdateCancelText,
                VerticalOptions = LayoutOptions.Center
            });
            attachRow.Add(new Label
            {
                Text = "Attach",
                FontFamily = "InterSemiBold",
                FontSize = 12,
                TextColor = _colorUpdateCancelText,
                VerticalOptions = LayoutOptions.Center
            });
            attachPill.Content = attachRow;
            var attachTap = new TapGestureRecognizer();
            attachTap.Tapped += (_, _) => PickAttachments();
            attachPill.GestureRecognizers.Add(attachTap);

            var attachBar = new HorizontalStackLayout
            {
                Spacing = 8,
                Margin = new Thickness(0, 0, 0, 6)
            };
            attachBar.Add(attachPill);
            attachBar.Add(countLabel);

            ItemsHost.Clear();
            ItemsHost.Add(entry);
            ItemsHost.Add(attachBar);
            ItemsHost.Add(chipsHost);
            ItemsHost.Add(noteLabel);
            RefreshAttachments();

            var capturedDirect = onSendDirect;
            var capturedEmail = onSendEmail;
            var emailButton = CreateActionButton("Send by email",
                () => capturedEmail?.Invoke(editor.Text ?? string.Empty),
                ActionButtonKind.Secondary);
            var sendButton = CreateActionButton("Send",
                () => capturedDirect?.Invoke(editor.Text ?? string.Empty, attachments.ToList()),
                ActionButtonKind.Primary);
            ItemsHost.Add(CreateActionPair(emailButton, sendButton));

            IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("OptionsSheet", "MALPLUS options sheet feedback failed: " + ex.Message);
        }
    }
}
