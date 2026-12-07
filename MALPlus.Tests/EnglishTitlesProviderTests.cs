using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.XShared.BL;
using Xunit;

namespace MALPlus.Tests;

public class EnglishTitlesProviderTests
{
    private sealed class FakeCache : IDataCache
    {
        public object Saved;
        public Task SaveData<T>(T data, string filename, string targetFolder) { Saved = data; return Task.CompletedTask; }
        public Task SaveDataRoaming<T>(T data, string filename) => SaveData(data, filename, "roaming");
        public Task<T> RetrieveData<T>(string filename, string originFolder, int expiration) => Task.FromResult(default(T));
        public Task<T> RetrieveDataRoaming<T>(string filename, int expiration) => Task.FromResult(default(T));
        public Task ClearApiRelatedCache() => Task.CompletedTask;
        public Task ClearAnimeListData() => Task.CompletedTask;
    }

    [Fact]
    public async Task ConcurrentAddOrUpdate_DoesNotCorrupt()
    {
        var cache = new FakeCache();
        var provider = new EnglishTitlesProvider(cache);
        await provider.Init();

        // Library fetch and details prefetch batches write titles concurrently; an
        // unsynchronised Dictionary corrupts its buckets and then throws on every access.
        var writers = Enumerable.Range(0, 8).Select(w => Task.Run(() =>
        {
            for (var i = 0; i < 5000; i++)
            {
                provider.AddOrUpdate(i, true, $"Title {i} from writer {w}");
                provider.TryGetEnglishTitleForSeries(i, true, out _);
            }
        })).ToArray();

        await Task.WhenAll(writers);

        for (var i = 0; i < 5000; i += 499)
            Assert.True(provider.TryGetEnglishTitleForSeries(i, true, out var title) && title != null);

        await provider.SaveData();
        var saved = Assert.IsType<Dictionary<string, string>>(cache.Saved);
        Assert.Equal(5000, saved.Count);
    }
}
