using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.AdapterModels;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Notifications;

namespace MALPlus.Services;


public class MauiDataCache : IDataCache
{
    private static readonly JsonSerializerOptions CacheSerializerOptions = new()
        {
            // Read-only properties are skipped when restoring unless the object is told to fill the
            // existing instance instead of replacing it. ProfileData exposes Friends that way, and with
            // the default handling the friends list came back empty every time the cache was read: the
            // friend feeds page therefore had nothing to iterate and showed "No activity yet", despite
            // the friend being right there.
            //
            // On this runtime the knob lives on JsonSerializerOptions as Preferred..., and it is the
            // preferred hint rather than a hard one, which is enough here because everything serialised
            // into the cache opts in unless it says otherwise.
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
        };

    // AnimeGeneralDetailsData has only settable properties (verified against its definition),
    // so the Populate creation handling buys it nothing and only slows the reflection path
    // on the hottest cache read in the app (every details open). Everything else keeps the
    // Populate options ProfileData.Friends depends on.
    private static readonly JsonSerializerOptions FastCacheOptions = new();

    private static JsonSerializerOptions OptionsFor<T>() =>
        typeof(T) == typeof(AnimeGeneralDetailsData) ? FastCacheOptions : CacheSerializerOptions;

    private static string Root => FileSystem.AppDataDirectory;
    private static readonly HashSet<string> EnsuredDirs = new();
    private const int LockStripeCount = 64;
    private static readonly SemaphoreSlim[] FileLocks = CreateLockStripes();

    private static SemaphoreSlim[] CreateLockStripes()
    {
        var stripes = new SemaphoreSlim[LockStripeCount];
        for (int i = 0; i < stripes.Length; i++)
            stripes[i] = new SemaphoreSlim(1, 1);
        return stripes;
    }

    private static SemaphoreSlim GetFileLock(string path)
    {
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(path ?? string.Empty);
        return FileLocks[(hash & 0x7FFFFFFF) % LockStripeCount];
    }

    private static readonly string[] RootApiCachePrefixes =
    {
        "anime_data_v",
        "manga_data_v",
        "seasonal_data",
        "top_",
        "topmanga_",
        "adapted_",
        "volatile_data_v"
    };

    private static bool IsRootApiCacheFile(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(name))
            return false;
        // Never touch vault files or settings.
        if (name.StartsWith("vault_", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !name.EndsWith(".json.tmp", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var prefix in RootApiCachePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static IEnumerable<string> SafeEnumerateRootApiCacheFiles()
    {
        try
        {
            if (!Directory.Exists(Root))
                return Array.Empty<string>();
            return Directory.EnumerateFiles(Root, "*", SearchOption.TopDirectoryOnly)
                .Where(IsRootApiCacheFile)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string Resolve(string filename, string folder)
    {
        var dir = string.IsNullOrEmpty(folder) ? Root : Path.Combine(Root, folder);
        // CreateDirectory is a stat+mkdir syscall, and this ran on EVERY cache read and
        // write. The folder set is tiny and fixed, so remember what we already made.
        lock (EnsuredDirs)
        {
            if (EnsuredDirs.Add(dir))
                Directory.CreateDirectory(dir);
        }
        return Path.Combine(dir, filename);
    }

    public async Task SaveData<T>(T data, string filename, string targetFolder)
    {
        var path = Resolve(filename, targetFolder);
        var typeInfo = MALPlus.XShared.Utils.AppJson.TryGetTypeInfo<T>();
        var json = typeInfo != null
            ? JsonSerializer.Serialize(data, typeInfo)
            : JsonSerializer.Serialize(data, OptionsFor<T>());
        var gate = GetFileLock(path);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var tmpPath = path + ".tmp";
            await File.WriteAllTextAsync(tmpPath, json).ConfigureAwait(false);
            File.Move(tmpPath, path, overwrite: true);
        }
        finally
        {
            gate.Release();
        }
    }

    public Task SaveDataRoaming<T>(T data, string filename)
    {
        return SaveData(data, filename, "roaming");
    }

    public async Task<T> RetrieveData<T>(string filename, string originFolder, int expiration)
    {
        var path = Resolve(filename, originFolder);
        var gate = GetFileLock(path);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(path))
                return default;
            if (expiration > 0 && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(expiration))
                return default;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            var readMs = sw.ElapsedMilliseconds;
            var typeInfo = MALPlus.XShared.Utils.AppJson.TryGetTypeInfo<T>();
            var result = typeInfo != null
                ? JsonSerializer.Deserialize(json, typeInfo)
                : JsonSerializer.Deserialize<T>(json, OptionsFor<T>());
            var totalMs = sw.ElapsedMilliseconds;
            if (totalMs > 80)
                AppLog.Warn("Perf", $"cache-retrieve {filename} read={readMs}ms deser={totalMs - readMs}ms jsonKB={json.Length / 1024} type={typeof(T).Name}");
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<T> RetrieveDataRoaming<T>(string filename, int expiration)
    {
        return RetrieveData<T>(filename, "roaming", expiration);
    }

public Task ClearApiRelatedCache()
    {
        // Do NOT call MALPlus.XShared.Utils.DataCache.ClearApiRelatedCache() from here.
        // That static method dispatches through the IoC, and IDataCache is registered as
        // MauiDataCache, so it re-entered this method forever and killed the process with
        // a StackOverflowException on hwuiTask1 right after a successful sign-in.
        lock (EnsuredDirs)
        {
            EnsuredDirs.Clear();
        }

        foreach (var dir in SafeEnumerateDirectories())
        {
            var name = Path.GetFileName(dir);
            // "roaming" is not API cache: it holds the seed import gate and the settings.
            if (name.Equals("roaming", StringComparison.OrdinalIgnoreCase))
                continue;
            TryDeleteDirectory(dir);
        }

        foreach (var file in SafeEnumerateRootApiCacheFiles())
        {
            try { File.Delete(file); }
            catch (Exception ex) { AppLog.Warn("MauiAdapters", "MALPLUS cache delete failed for " + file + ": " + ex.Message); }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    ///     How many files the cache holds. The setting page shows this, and it used to be a
    ///     placeholder that nothing ever filled in.
    /// </summary>
    public int CountCachedFiles()
    {
        var total = 0;

        foreach (var dir in SafeEnumerateDirectories())
        {
            var name = Path.GetFileName(dir);
            // Same rule the wipe follows, so the number describes what "Clear caches" would remove.
            if (name.Equals("roaming", StringComparison.OrdinalIgnoreCase))
                continue;
            total += CountFilesIn(dir);
        }
        total += SafeEnumerateRootApiCacheFiles().Count();
        return total;
    }

    private static int CountFilesIn(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public Task ClearAnimeListData()
    {
        return ClearApiRelatedCache();
    }

    private static IEnumerable<string> SafeEnumerateDirectories()
    {
        try
        {
            return Directory.Exists(Root) ? Directory.EnumerateDirectories(Root).ToList() : new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            AppLog.Warn("MauiAdapters", "MALPLUS cache delete failed for " + dir + ": " + ex.Message);
        }
    }
}
