#if ANDROID
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using Android.Widget;
using MALPlus.Converters;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MALPlus.Services;

/// <summary>
///     In-memory downsampled poster thumbnail cache for Android list/grid cards.
///     Decodes cached disk files at ~300x450px on a background thread and applies
///     bitmaps directly to the native <see cref="ImageView" />, avoiding full-res
///     Glide decode stalls and GC spikes during fast flings while keeping
///     full-resolution artwork on detail pages.
/// </summary>
internal static class AndroidPosterThumbnailCache
{
    private const int TargetWidthPx = 360;
    private const int TargetHeightPx = 540;
    private const long MaxCacheBytes = 80L * 1024 * 1024;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap, int Bytes)>> Index = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Key, Bitmap Bitmap, int Bytes)> LruOrder = new();
    private static long _currentBytes;

    private static readonly ConcurrentDictionary<string, Task<Bitmap>> InFlightDecodes = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim DecodeGate = new(3);

    public static bool Apply(Image image, string url, Func<bool> isStillValid)
    {
        if (image == null || string.IsNullOrWhiteSpace(url))
            return false;

        if (url.StartsWith("res://", StringComparison.Ordinal))
            return false;

        // Never leave a MAUI/Glide Image.Source active on Android poster cells:
        // Glide's async callbacks do not cancel synchronously on Source=null
        // and would race with recycled ViewHolders.
        if (image.Source != null)
            image.Source = null;

        if (image.Handler?.PlatformView is not ImageView iv)
            return true;

        var cleanUrl = StringToImageSourceConverter.StripCacheBuster(url);
        if (TryGetCached(cleanUrl, out var cached))
        {
            if (isStillValid())
                iv.SetImageBitmap(cached);
            return true;
        }

        iv.SetImageDrawable(null);
        _ = ApplyAsync(image, iv, cleanUrl, isStillValid);
        return true;
    }

    /// <summary>
    ///     Direct native-view overload: returns true if cached synchronously (invoking <paramref name="onBitmap"/> immediately),
    ///     or false after scheduling an async download/decode that invokes <paramref name="onBitmap"/> on the UI thread.
    /// </summary>
    public static bool ApplyToCallback(string url, Func<bool> isStillValid, Action<Bitmap> onBitmap)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("res://", StringComparison.Ordinal))
        {
            onBitmap?.Invoke(null);
            return true;
        }

        var cleanUrl = StringToImageSourceConverter.StripCacheBuster(url);
        if (TryGetCached(cleanUrl, out var cached))
        {
            if (isStillValid())
                onBitmap?.Invoke(cached);
            return true;
        }

        _ = ApplyToCallbackAsync(cleanUrl, isStillValid, onBitmap);
        return false;
    }

    private static async Task ApplyToCallbackAsync(string cleanUrl, Func<bool> isStillValid, Action<Bitmap> onBitmap)
    {
        try
        {
            if (!isStillValid())
                return;

            string path = null;
            var isHttp = cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            if (!isHttp && System.IO.File.Exists(cleanUrl))
            {
                path = cleanUrl;
            }
            else
            {
                path = StringToImageSourceConverter.TryGetCachedFilePath(cleanUrl);
                if (string.IsNullOrEmpty(path) && isHttp)
                {
                    await StringToImageSourceConverter.PrewarmUrlAsync(cleanUrl).ConfigureAwait(false);
                    if (!isStillValid())
                        return;
                    path = StringToImageSourceConverter.TryGetCachedFilePath(cleanUrl);
                }
            }

            if (string.IsNullOrEmpty(path) || !isStillValid())
                return;

            var bmp = await GetOrDecodeAsync(cleanUrl, path).ConfigureAwait(false);
            if (bmp == null || bmp.IsRecycled || !isStillValid())
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    if (!isStillValid() || bmp.IsRecycled)
                        return;
                    onBitmap?.Invoke(bmp);
                }
                catch { }
            });
        }
        catch { }
    }

    public static void Prewarm(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("res://", StringComparison.Ordinal))
            return;
        // Leave decode slots available for visible cards calling Apply().
        if (DecodeGate.CurrentCount <= 1)
            return;
        var cleanUrl = StringToImageSourceConverter.StripCacheBuster(url);
        if (TryGetCached(cleanUrl, out _))
            return;
        var path = StringToImageSourceConverter.TryGetCachedFilePath(cleanUrl);
        if (!string.IsNullOrEmpty(path))
            _ = GetOrDecodeAsync(cleanUrl, path);
    }

    private static async Task ApplyAsync(Image image, ImageView expectedIv, string cleanUrl, Func<bool> isStillValid)
    {
        try
        {
            if (!isStillValid())
                return;

            string path = null;
            var isHttp = cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            if (!isHttp && System.IO.File.Exists(cleanUrl))
            {
                path = cleanUrl;
            }
            else
            {
                path = StringToImageSourceConverter.TryGetCachedFilePath(cleanUrl);
                if (string.IsNullOrEmpty(path) && isHttp)
                {
                    await StringToImageSourceConverter.PrewarmUrlAsync(cleanUrl).ConfigureAwait(false);
                    if (!isStillValid())
                        return;
                    path = StringToImageSourceConverter.TryGetCachedFilePath(cleanUrl);
                }
            }

            if (string.IsNullOrEmpty(path) || !isStillValid())
                return;

            var bmp = await GetOrDecodeAsync(cleanUrl, path).ConfigureAwait(false);
            if (bmp == null || bmp.IsRecycled || !isStillValid())
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    if (!isStillValid() || bmp.IsRecycled)
                        return;
                    if (ReferenceEquals(image.Handler?.PlatformView, expectedIv))
                        expectedIv.SetImageBitmap(bmp);
                }
                catch { }
            });
        }
        catch { }
    }

    private static Task<Bitmap> GetOrDecodeAsync(string url, string path)
    {
        return InFlightDecodes.GetOrAdd(url, static (key, filePath) => DecodeAndCacheAsync(key, filePath), path);
    }

    private static async Task<Bitmap> DecodeAndCacheAsync(string url, string path)
    {
        try
        {
            if (TryGetCached(url, out var existing))
                return existing;

            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (TryGetCached(url, out existing))
                    return existing;

                var bmp = await Task.Run(() => DecodeDownsampled(path)).ConfigureAwait(false);
                if (bmp != null)
                    PutCached(url, bmp);
                return bmp;
            }
            finally
            {
                DecodeGate.Release();
            }
        }
        finally
        {
            InFlightDecodes.TryRemove(url, out _);
        }
    }

    private static Bitmap DecodeDownsampled(string path)
    {
        try
        {
            using var boundsOpts = new BitmapFactory.Options
            {
                InJustDecodeBounds = true
            };
            BitmapFactory.DecodeFile(path, boundsOpts);
            if (boundsOpts.OutWidth <= 0 || boundsOpts.OutHeight <= 0)
                return null;

            using var decodeOpts = new BitmapFactory.Options
            {
                InSampleSize = CalculateInSampleSize(boundsOpts.OutWidth, boundsOpts.OutHeight, TargetWidthPx, TargetHeightPx),
                InPreferredConfig = Bitmap.Config.Argb8888
            };
            return BitmapFactory.DecodeFile(path, decodeOpts);
        }
        catch
        {
            return null;
        }
    }

    private static int CalculateInSampleSize(int width, int height, int reqWidth, int reqHeight)
    {
        int inSampleSize = 1;
        if (height > reqHeight || width > reqWidth)
        {
            int halfHeight = height / 2;
            int halfWidth = width / 2;
            while ((halfHeight / inSampleSize) >= reqHeight && (halfWidth / inSampleSize) >= reqWidth)
                inSampleSize *= 2;
        }
        return inSampleSize;
    }

    private static bool TryGetCached(string key, out Bitmap bitmap)
    {
        lock (CacheLock)
        {
            if (Index.TryGetValue(key, out var node))
            {
                if (node.Value.Bitmap == null || node.Value.Bitmap.IsRecycled)
                {
                    _currentBytes -= node.Value.Bytes;
                    LruOrder.Remove(node);
                    Index.Remove(key);
                    bitmap = null;
                    return false;
                }
                LruOrder.Remove(node);
                LruOrder.AddFirst(node);
                bitmap = node.Value.Bitmap;
                return true;
            }
            bitmap = null;
            return false;
        }
    }

    private static void PutCached(string key, Bitmap bitmap)
    {
        if (bitmap == null || bitmap.IsRecycled)
            return;
        int bytes = bitmap.AllocationByteCount;
        if (bytes <= 0)
            bytes = TargetWidthPx * TargetHeightPx * 4;

        lock (CacheLock)
        {
            if (Index.TryGetValue(key, out var existing))
            {
                _currentBytes -= existing.Value.Bytes;
                LruOrder.Remove(existing);
                Index.Remove(key);
            }

            var node = LruOrder.AddFirst((key, bitmap, bytes));
            Index[key] = node;
            _currentBytes += bytes;

            while (_currentBytes > MaxCacheBytes && LruOrder.Last != null)
            {
                var last = LruOrder.Last;
                _currentBytes -= last.Value.Bytes;
                LruOrder.RemoveLast();
                Index.Remove(last.Value.Key);
            }
        }
    }
}
#endif
