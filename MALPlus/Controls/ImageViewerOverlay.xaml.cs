using System;
using MALPlus.Services;
using MALPlus.XShared.Utils;

namespace MALPlus.Controls;

/// <summary>
///     Full screen cover viewer: the poster at its original size, with a save button.
///     Dropped into a details page and driven with <see cref="Show" /> / <see cref="Hide" />.
/// </summary>
public partial class ImageViewerOverlay : ContentView
{
    private string _url;
    private string _title;

    public ImageViewerOverlay()
    {
        InitializeComponent();
    }

    public bool IsOpen => Root.IsVisible;

    public void Show(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        _url = url;
        _title = title;

        // The cards draw the large variant; the viewer asks MAL for the untouched file.
        var original = MalImageUrl.Original(url);
        FullImage.Source = new UriImageSource
        {
            Uri = new Uri(original),
            CachingEnabled = true,
            CacheValidity = TimeSpan.FromDays(3)
        };

        TitleLabel.Text = title ?? string.Empty;
        StatusLabel.IsVisible = false;
        SaveButton.IsEnabled = true;
        Root.IsVisible = true;
    }

    public void Hide()
    {
        Root.IsVisible = false;
        FullImage.Source = null;
        StatusLabel.IsVisible = false;
        _url = null;
        _title = null;
    }

    private void OnCloseClicked(object sender, EventArgs e) => Hide();

    private async void OnSaveClicked(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_url))
            return;

        SaveButton.IsEnabled = false;
        StatusLabel.Text = "Saving…";
        StatusLabel.IsVisible = true;

        var saved = await ImageSaveService.SaveAsync(_url, _title);

        StatusLabel.Text = saved ? "Saved to Pictures" : "Couldn't save the image";
        SaveButton.IsEnabled = true;
    }
}