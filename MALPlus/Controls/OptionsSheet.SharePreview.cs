using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet
{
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
}
