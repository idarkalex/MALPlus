using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace MALPlus.Services;

/// <summary>
///     Downloads a cover and writes it to the device's Pictures folder.
///
///     Android 10+ goes through MediaStore, which needs no permission and shows up in the
///     gallery straight away. Older Android writes the file into the public Pictures folder
///     and asks the media scanner to index it. Windows uses the Pictures known folder.
/// </summary>
public static class ImageSaveService
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip |
                                     DecompressionMethods.Deflate |
                                     DecompressionMethods.Brotli
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        return client;
    }

    /// <summary>
    ///     Saves the picture behind <paramref name="url" /> and returns whether it landed on disk.
    ///     Never throws: the caller only needs to know if it worked.
    /// </summary>
    public static async Task<bool> SaveAsync(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        try
        {
            var bytes = await Client.GetByteArrayAsync(uri).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0)
                return false;

            var ext = GuessExtension(uri, bytes);
            var name = BuildFileName(title, ext);

#if ANDROID
            return SaveAndroid(bytes, name, ext);
#elif WINDOWS
            return await SaveWindowsAsync(bytes, name).ConfigureAwait(false);
#else
            return false;
#endif
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS save failed: " + ex);
            return false;
        }
    }

    /// <summary>
    ///     Downloads the picture into the app cache and returns its path, ready to be shared.
    ///     Returns null when it cannot be fetched.
    /// </summary>
    public static async Task<string> DownloadToCacheAsync(string url, string title)
    {
        var bytes = await FetchBytesAsync(url).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
            return null;

        try
        {
            var uri = new Uri(url);
            var ext = GuessExtension(uri, bytes);
            var name = BuildFileName(title, ext);
            var path = Path.Combine(Microsoft.Maui.Storage.FileSystem.CacheDirectory, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS share failed: " + ex);
            return null;
        }
    }

    /// <summary>
    ///     Fetches the raw bytes of a remote picture. Returns null for anything that is not a plain
    ///     http(s) URL or that fails to download. Used by save, share and the viewer's aspect probe.
    /// </summary>
    public static async Task<byte[]> FetchBytesAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        try
        {
            var bytes = await Client.GetByteArrayAsync(uri).ConfigureAwait(false);
            return bytes != null && bytes.Length > 0 ? bytes : null;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS fetch failed: " + ex);
            return null;
        }
    }

    private static string BuildFileName(string title, string ext)
    {
        var stem = new StringBuilder(48);
        if (!string.IsNullOrWhiteSpace(title))
        {
            foreach (var ch in title.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '_')
                    stem.Append(ch);
                if (stem.Length >= 60)
                    break;
            }
        }

        var clean = stem.ToString().Trim().Replace(' ', '-');
        if (clean.Length == 0)
            clean = "cover";
        return clean + ext;
    }

    private static string GuessExtension(Uri uri, byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ".png";
        if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
            bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            return ".webp";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";

        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path.EndsWith(".png", StringComparison.Ordinal)) return ".png";
        if (path.EndsWith(".webp", StringComparison.Ordinal)) return ".webp";
        if (path.EndsWith(".jpeg", StringComparison.Ordinal)) return ".jpg";
        return ".jpg";
    }

    private static string Mime(string ext) => ext switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

#if ANDROID
    private static bool SaveAndroid(byte[] bytes, string name, string ext)
    {
        try
        {
            var resolver = Android.App.Application.Context.ContentResolver;
            var collection = Android.Provider.MediaStore.Images.Media.ExternalContentUri;

            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Q)
            {
                // Column names as literals: the typed constants live under namespaces the
                // .NET Android bindings do not expose for every API level.
                var values = new Android.Content.ContentValues();
                // The images table names the column _display_name (the media table uses
                // display_name); the provider rejects the latter on insert.
                values.Put("_display_name", name);
                values.Put("mime_type", Mime(ext));
                values.Put("relative_path", "Pictures/MALPlus");
                values.Put("is_pending", 1);

                var item = resolver.Insert(collection, values);
                if (item == null)
                    return false;

                using (var stream = resolver.OpenOutputStream(item))
                {
                    if (stream == null)
                        return false;
                    stream.Write(bytes, 0, bytes.Length);
                }

                var done = new Android.Content.ContentValues();
                done.Put("is_pending", 0);
                resolver.Update(item, done, null, null);
                return true;
            }

            // API 24-28: public Pictures folder plus a media scan so the gallery sees it.
            var pictures = Android.OS.Environment.GetExternalStoragePublicDirectory(
                Android.OS.Environment.DirectoryPictures);
            var dir = new Java.IO.File(pictures, "MALPlus");
            if (!dir.Exists())
                dir.Mkdirs();

            var file = new Java.IO.File(dir, name);
            using (var stream = new Java.IO.FileOutputStream(file))
            {
                stream.Write(bytes);
            }

            Android.Media.MediaScannerConnection.ScanFile(
                Android.App.Application.Context,
                new[] { file.AbsolutePath },
                new[] { Mime(ext) },
                null);
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS save android failed: " + ex);
            return false;
        }
    }
#endif

#if WINDOWS
    private static Task<bool> SaveWindowsAsync(byte[] bytes, string name)
    {
        try
        {
            // KnownFolders needs a package identity, which the unpackaged build does not have,
            // so the plain Pictures path is used instead: same folder, no capability required.
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(pictures))
                return Task.FromResult(false);

            var dir = Path.Combine(pictures, "MALPlus");
            Directory.CreateDirectory(dir);

            var path = Path.Combine(dir, name);
            File.WriteAllBytes(path, bytes);
            return Task.FromResult(true);
        }
        catch (Exception)
        {
            return Task.FromResult(false);
        }
    }
#endif
}