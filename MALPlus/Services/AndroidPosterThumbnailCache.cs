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
    private const int TargetWidthPx = 240;
    private const int TargetHeightPx = 360;
    private const long MaxCacheBytes = 48L * 1024 * 1024;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap, int Bytes)>> Index = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Key, Bitmap Bitmap, int Bytes)> LruOrder = new();
    private static long _currentBytes;

    private static readonly ConcurrentDictionary<string, Task<Bitmap>> InFlightDecodes = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim DecodeGate = new(3);

    public static bool TryApply(Image image, string url, Func<string> getCurrentUrl)
    {
        if (image == null || string.IsNullOrWhiteSpace(url))
            return false;

        if (image.Handler?.PlatformView is not ImageView iv)
            return false;

        if (TryGetCached(url, out var cached))
        {
            if (image.Source != null)
                image.Source = null;
            iv.SetImageBitmap(cached);
            return true;
        }

        var path = StringToImageSourceConverter.TryGetCachedFilePath(url);
        if (string.IsNullOrEmpty(path))
            return false;

        if (image.Source != null)
            image.Source = null;
        iv.SetImageDrawable(null);

        _ = ApplyDecodedAsync(image, url, path, getCurrentUrl);
        return true;
    }

    public static void Prewarm(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        if (TryGetCached(url, out _))
            return;
        var path = StringToImageSourceConverter.TryGetCachedFilePath(url);
        if (!string.IsNullOrEmpty(path))
            _ = GetOrDecodeAsync(url, path);
    }

    private static async Task ApplyDecodedAsync(Image image, string url, string path, Func<string> getCurrentUrl)
    {
        try
        {
            var bmp = await GetOrDecodeAsync(url, path).ConfigureAwait(false);
            if (bmp == null || bmp.IsRecycled)
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    if (!string.Equals(getCurrentUrl(), url, StringComparison.Ordinal))
                        return;
                    if (image.Handler?.PlatformView is ImageView iv && !bmp.IsRecycled)
                        iv.SetImageBitmap(bmp);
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
                InPreferredConfig = Bitmap.Config.Rgb565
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
            bytes = TargetWidthPx * TargetHeightPx * 2;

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
