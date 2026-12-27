#if ANDROID
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Android.Graphics;

namespace MALPlus.Services;

public static class WidgetPosterCache
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static string GetPosterPath(int malId)
    {
        var dir = System.IO.Path.Combine(FileSystem.CacheDirectory, "widget_posters");
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        return System.IO.Path.Combine(dir, $"{malId}.jpg");
    }

    public static Bitmap GetOrDownloadBitmap(int malId, string imgUrl, bool allowNetwork = true)
    {
        if (malId <= 0 && string.IsNullOrWhiteSpace(imgUrl))
            return null;

        try
        {
            var urlKey = !string.IsNullOrWhiteSpace(imgUrl)
                ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(imgUrl)))[..16]
                : "empty";
            var path = malId > 0
                ? GetPosterPath(malId)
                : System.IO.Path.Combine(FileSystem.CacheDirectory, "widget_posters", $"url_{urlKey}.jpg");

            if (!File.Exists(path) && allowNetwork && !string.IsNullOrWhiteSpace(imgUrl))
            {
                var bytes = Client.GetByteArrayAsync(imgUrl).GetAwaiter().GetResult();
                if (bytes != null && bytes.Length > 0)
                {
                    var dir = System.IO.Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllBytes(path, bytes);
                }
            }

            if (!File.Exists(path))
                return null;

            var opts = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(path, opts);

            var maxDim = 180;
            var sample = 1;
            while (opts.OutWidth / sample > maxDim || opts.OutHeight / sample > maxDim)
                sample *= 2;

            var decodeOpts = new BitmapFactory.Options
            {
                InSampleSize = sample,
                InPreferredConfig = Bitmap.Config.Rgb565
            };
            return BitmapFactory.DecodeFile(path, decodeOpts);
        }
        catch
        {
            return null;
        }
    }
}
#endif
