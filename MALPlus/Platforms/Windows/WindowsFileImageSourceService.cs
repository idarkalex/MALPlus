#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using WImageSource = Microsoft.UI.Xaml.Media.ImageSource;
using MALPlus.Services;

namespace MALPlus.Platforms.Windows;

/// <summary>
///     Custom file image source service for Windows Desktop (WinUI 3 unpackaged).
///     Resolves assets regardless of whether referenced with or without extension,
///     with .svg or .png, and handles Resizetizer's generated .scale-*.png variants cleanly.
/// </summary>
public class WindowsFileImageSourceService : ImageSourceService, IImageSourceService<IFileImageSource>
{
    private static readonly string BaseDir = AppContext.BaseDirectory;
    private static readonly ConcurrentDictionary<string, WImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, WImageSource> ImgCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, WImageSource> FullImgCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentQueue<string> ImgCacheOrder = new();
    private static readonly ConcurrentQueue<string> FullImgCacheOrder = new();
    private static readonly ConcurrentDictionary<string, string?> ResolvedPaths = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxImgCacheEntries = 400;
    private const int MaxFullImgCacheEntries = 48;

    public override Task<IImageSourceServiceResult<WImageSource>?> GetImageSourceAsync(IImageSource imageSource, float scale = 1, CancellationToken cancellationToken = default) =>
        GetImageSourceAsync((IFileImageSource)imageSource, scale, cancellationToken);

    public async Task<IImageSourceServiceResult<WImageSource>?> GetImageSourceAsync(IFileImageSource imageSource, float scale = 1, CancellationToken cancellationToken = default)
    {
        if (imageSource == null || imageSource.IsEmpty || string.IsNullOrWhiteSpace(imageSource.File))
            return null;

        var filename = imageSource.File;
        var isPosterImg = filename.EndsWith(".img", StringComparison.OrdinalIgnoreCase);
        var isFullRes = MALPlus.Converters.FullResFileImageSource.IsFullRes(imageSource);
        var useStaticCache = !isPosterImg;

        if (useStaticCache && Cache.TryGetValue(filename, out var cached))
            return new ImageSourceServiceResult(cached);
        if (isPosterImg)
        {
            if (isFullRes && FullImgCache.TryGetValue(filename, out var cachedFull))
                return new ImageSourceServiceResult(cachedFull);
            if (!isFullRes && ImgCache.TryGetValue(filename, out var cachedImg))
                return new ImageSourceServiceResult(cachedImg);
        }

        try
        {
            var resolvedPath = ResolveFilePath(filename);
            if (!string.IsNullOrEmpty(resolvedPath))
            {
                if (cancellationToken.IsCancellationRequested)
                    return null;

                return await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (cancellationToken.IsCancellationRequested)
                        return null;
                    try
                    {
                        if (useStaticCache && Cache.TryGetValue(filename, out var c))
                            return new ImageSourceServiceResult(c);
                        if (isPosterImg)
                        {
                            if (isFullRes && FullImgCache.TryGetValue(filename, out var cf))
                                return new ImageSourceServiceResult(cf);
                            if (!isFullRes && ImgCache.TryGetValue(filename, out var ci))
                                return new ImageSourceServiceResult(ci);
                        }

                        // Let WinUI's native WIC decoder load and decode the file asynchronously
                        // off the UI thread — avoids allocating a managed byte[] and stalling the
                        // dispatcher with SetSourceAsync for every poster on the page.
                        var bitmap = new BitmapImage();
                        if (isPosterImg && !isFullRes)
                            bitmap.DecodePixelWidth = 320;
                        bitmap.UriSource = new Uri(resolvedPath);
                        if (useStaticCache)
                            Cache[filename] = bitmap;
                        else if (isFullRes)
                            CacheFullPosterBitmap(filename, bitmap);
                        else
                            CachePosterBitmap(filename, bitmap);
                        return (IImageSourceServiceResult<WImageSource>?)new ImageSourceServiceResult(bitmap);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("WindowsFileImageSourceService", $"[WindowsFileImageSourceService] UI thread BitmapImage failed: {ex.Message}");
                        return null;
                    }
                });
            }

            var resourceName = Path.GetFileName(filename);
            return await MainThread.InvokeOnMainThreadAsync(() =>
            {
                try
                {
                    var fallback = new BitmapImage(new Uri("ms-appx:///" + resourceName));
                    return (IImageSourceServiceResult<WImageSource>?)new ImageSourceServiceResult(fallback);
                }
                catch
                {
                    return null;
                }
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("WindowsFileImageSourceService", $"[WindowsFileImageSourceService] Failed to load '{filename}': {ex.Message}");
            return null;
        }
    }

    private static void CachePosterBitmap(string key, WImageSource bitmap)
    {
        if (ImgCache.TryAdd(key, bitmap))
        {
            ImgCacheOrder.Enqueue(key);
            while (ImgCache.Count > MaxImgCacheEntries && ImgCacheOrder.TryDequeue(out var oldest))
                ImgCache.TryRemove(oldest, out _);
        }
    }

    private static void CacheFullPosterBitmap(string key, WImageSource bitmap)
    {
        if (FullImgCache.TryAdd(key, bitmap))
        {
            FullImgCacheOrder.Enqueue(key);
            while (FullImgCache.Count > MaxFullImgCacheEntries && FullImgCacheOrder.TryDequeue(out var oldest))
                FullImgCache.TryRemove(oldest, out _);
        }
    }

    private static string? ResolveFilePath(string filename)
    {
        if (ResolvedPaths.TryGetValue(filename, out var cachedPath))
            return cachedPath;

        string? found = null;
        if (Path.IsPathRooted(filename))
        {
            if (File.Exists(filename))
                found = filename;
            // Do not permanently cache negative hits for .img files that may be downloading.
            if (found != null || !filename.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
                ResolvedPaths[filename] = found;
            return found;
        }

        var clean = Path.GetFileName(filename);
        if (clean.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            clean = clean[..^4];
        else if (clean.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            clean = clean[..^4];

        string[] searchDirs = [BaseDir, Path.Combine(BaseDir, "Assets")];
        string[] candidateExtensions = [".png", ".scale-100.png", ".scale-150.png", ".scale-200.png", ".scale-125.png", ".scale-400.png", ".jpg", ".jpeg", ".svg", ""];

        foreach (var dir in searchDirs)
        {
            if (!Directory.Exists(dir)) continue;

            var direct = Path.Combine(dir, filename);
            if (File.Exists(direct))
            {
                found = direct;
                break;
            }

            foreach (var ext in candidateExtensions)
            {
                var candidate = Path.Combine(dir, clean + ext);
                if (File.Exists(candidate))
                {
                    found = candidate;
                    break;
                }
            }
            if (found != null) break;
        }

        ResolvedPaths[filename] = found;
        return found;
    }
}
