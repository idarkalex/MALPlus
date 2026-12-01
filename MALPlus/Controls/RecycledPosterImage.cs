using System.Globalization;
using MALPlus.Converters;

namespace MALPlus.Controls;

/// <summary>
/// Lightweight poster image wrapper for CollectionView rows that synchronously clears
/// <see cref="Image.Source" /> before binding a new URL and when returning a cell to the pool,
/// preventing recycled Android/WinUI containers from briefly showing prior artwork.
/// </summary>
public sealed class RecycledPosterImage : ContentView
{
    private static readonly StringToImageSourceConverter SharedImageConverter = new();

    public static readonly BindableProperty ImageUrlProperty =
        BindableProperty.Create(nameof(ImageUrl), typeof(string), typeof(RecycledPosterImage), default(string),
            propertyChanged: (bindable, _, newValue) => ((RecycledPosterImage)bindable).UpdateImage(newValue as string));

    public static readonly BindableProperty ImageAspectProperty =
        BindableProperty.Create(nameof(ImageAspect), typeof(Aspect), typeof(RecycledPosterImage), Aspect.AspectFill,
            propertyChanged: (bindable, _, newValue) =>
            {
                if (newValue is Aspect aspect)
                    ((RecycledPosterImage)bindable)._image.Aspect = aspect;
            });

    private readonly Image _image;
    private string _appliedUrl;
    private bool _hadNonNullBindingContext;

    public string ImageUrl
    {
        get => (string)GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    public Aspect ImageAspect
    {
        get => (Aspect)GetValue(ImageAspectProperty);
        set => SetValue(ImageAspectProperty, value);
    }

    public RecycledPosterImage()
    {
        _image = new Image
        {
            Aspect = Aspect.AspectFill
        };
        Content = _image;
    }

    private void UpdateImage(string url)
    {
        if (string.Equals(_appliedUrl, url, StringComparison.Ordinal))
            return;

        _appliedUrl = url;
        _image.Source = null;
        if (string.IsNullOrWhiteSpace(url))
            return;

        _image.Source = SharedImageConverter.Convert(url, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext != null)
        {
            _hadNonNullBindingContext = true;
            return;
        }

        if (_hadNonNullBindingContext)
        {
            _hadNonNullBindingContext = false;
            UpdateImage(null);
        }
    }
}
