using System;
using System.Net.Http;
using System.Threading.Tasks;
using MALPlus.Adapters;

namespace MALPlus.Services;

public sealed class MauiPinTileService : IPinTileService
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(5) };

    public bool IsSupported
    {
        get
        {
#if ANDROID
            try
            {
                var ctx = Platform.CurrentActivity ?? Android.App.Application.Context;
                return AndroidX.Core.Content.PM.ShortcutManagerCompat.IsRequestPinShortcutSupported(ctx);
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }
    }

    public async Task<bool> PinAnimeAsync(int malId, string title, string imageUrl, bool isManga = false)
    {
#if ANDROID
        try
        {
            var ctx = Platform.CurrentActivity ?? Android.App.Application.Context;
            if (!AndroidX.Core.Content.PM.ShortcutManagerCompat.IsRequestPinShortcutSupported(ctx))
                return false;

            AndroidX.Core.Graphics.Drawable.IconCompat icon = null;
            if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                try
                {
                    var bytes = await SharedClient.GetByteArrayAsync(imageUrl).ConfigureAwait(false);
                    var bmp = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
                    if (bmp != null)
                        icon = AndroidX.Core.Graphics.Drawable.IconCompat.CreateWithBitmap(bmp);
                }
                catch { }
            }

            icon ??= AndroidX.Core.Graphics.Drawable.IconCompat.CreateWithResource(ctx, Resource.Mipmap.ic_launcher_malplus);

            var deepLink = $"malplus://animedetails?id={malId}&manga={isManga.ToString().ToLowerInvariant()}";
            var intent = new Android.Content.Intent(ctx, typeof(MainActivity));
            intent.SetAction(Android.Content.Intent.ActionView);
            intent.SetData(Android.Net.Uri.Parse(deepLink));
            intent.AddFlags(Android.Content.ActivityFlags.ClearTop | Android.Content.ActivityFlags.SingleTop);

            var shortcutId = $"malplus_{(isManga ? "manga" : "anime")}_{malId}";
            var label = string.IsNullOrWhiteSpace(title) ? $"MAL+ #{malId}" : title;

            var shortcut = new AndroidX.Core.Content.PM.ShortcutInfoCompat.Builder(ctx, shortcutId)
                .SetShortLabel(label)
                .SetLongLabel(label)
                .SetIcon(icon)
                .SetIntent(intent)
                .Build();

            return await MainThread.InvokeOnMainThreadAsync(() =>
                AndroidX.Core.Content.PM.ShortcutManagerCompat.RequestPinShortcut(ctx, shortcut, null));
        }
        catch (Exception ex)
        {
            AppLog.Warn("PinTile", "PinAnimeAsync failed: " + ex.Message);
            return false;
        }
#else
        await Task.CompletedTask;
        return false;
#endif
    }
}
