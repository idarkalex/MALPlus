using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.AdapterModels;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Forums;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MALPlus.Tests;

public class SecurityAndFixesTests
{
    private sealed class FakeAppData : IApplicationDataService
    {
        private readonly Dictionary<string, object> _store = new();
        private readonly Dictionary<RoamingDataTypes, object> _roaming = new();
        public object this[string key]
        {
            get => _store.TryGetValue(key, out var val) ? val : null;
            set => _store[key] = value;
        }
        public object this[RoamingDataTypes key]
        {
            get => _roaming.TryGetValue(key, out var val) ? val : null;
            set => _roaming[key] = value;
        }
    }

    private sealed class FakeDataCache : IDataCache
    {
        public int SaveCount { get; private set; }
        public Task SaveData<T>(T data, string filename, string targetFolder) { SaveCount++; return Task.CompletedTask; }
        public Task SaveDataRoaming<T>(T data, string filename) { SaveCount++; return Task.CompletedTask; }
        public Task<T> RetrieveData<T>(string filename, string originFolder, int expiration) => Task.FromResult(default(T));
        public Task<T> RetrieveDataRoaming<T>(string filename, int expiration) => Task.FromResult(default(T));
        public Task ClearApiRelatedCache() => Task.CompletedTask;
        public Task ClearAnimeListData() => Task.CompletedTask;
    }

    private static void EnsureServicesRegistered()
    {
        if (AppServices.IsBuilt)
            return;
        AppServices.Services.AddSingleton<IApplicationDataService, FakeAppData>();
        AppServices.Services.AddSingleton<IDataCache, FakeDataCache>();
        AppServices.Build();
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    public void BBCode_StripsUnsafeUrlAndImageSchemes(string unsafeUrl)
    {
        var linkHtml = BBCode.BBCode.ToHtml($"[url={unsafeUrl}]click[/url]");
        Assert.DoesNotContain("javascript:", linkHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text/html", linkHtml, StringComparison.OrdinalIgnoreCase);

        var imgHtml = BBCode.BBCode.ToHtml($"[img]{unsafeUrl}[/img]");
        Assert.DoesNotContain("javascript:", imgHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text/html", imgHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BBCode_AllowsSafeHttpsLinksAndColors_AndBlocksCssInjection()
    {
        var ok = BBCode.BBCode.ToHtml("[url=https://myanimelist.net/anime/1][color=#ff5500]Bebop[/color][/url]");
        Assert.Contains("https://myanimelist.net/anime/1", ok, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("color:#ff5500", ok, StringComparison.OrdinalIgnoreCase);

        var injected = BBCode.BBCode.ToHtml("[color=red;background:url(javascript:alert(1))]x[/color]");
        Assert.DoesNotContain("javascript:", injected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("background:", injected, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("color:inherit", injected, StringComparison.OrdinalIgnoreCase);

        var badSize = BBCode.BBCode.ToHtml("[size=10px;position:fixed]x[/size]");
        Assert.DoesNotContain("position:", badSize, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("font-size:inherit", badSize, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.com/?x=https://myanimelist.net/anime/123")]
    [InlineData("https://myanimelist.net/forum/?topicid=123#m")]
    public void MalLinkParser_HandlesMalformedAndSpoofedUrlsSafely(string url)
    {
        var result = MalLinkParser.GetNavigationParametersForUrl(url);
        if (url != null && url.Contains("topicid=123"))
            Assert.NotNull(result);
        else
            Assert.Null(result);
    }

    [Fact]
    public void LogInViewModel_PkceVerifier_UsesRfc7636CharsAndIsUnique()
    {
        var a = LogInViewModel.RandomString(64);
        var b = LogInViewModel.RandomString(64);
        Assert.Equal(64, a.Length);
        Assert.NotEqual(a, b);
        const string allowed = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";
        foreach (var ch in a)
            Assert.Contains(ch, allowed);
    }

    [Fact]
    public async Task HandyDataStorage_SafeBeforeInit_UnstarMissingNoThrow_AndResetsDirtyFlag()
    {
        EnsureServicesRegistered();
        var cache = new FakeDataCache();
        var storage = new HandyDataStorage(new FakeAppData(), cache);
        var poster = new MalUser { Name = "tester" };

        Assert.False(storage.IsMessageStarred("999", poster));
        storage.UnstarForumMessage("999", poster); // should not throw ArgumentOutOfRangeException

        storage.StarForumMessage(new StarredForumMessage { MessageId = "42", Poster = poster });
        Assert.True(storage.IsMessageStarred("42", poster));

        await storage.SaveData();
        Assert.Equal(1, cache.SaveCount);
        await storage.SaveData();
        Assert.Equal(1, cache.SaveCount); // dirty flag was reset
    }

    [Fact]
    public void ContentFilter_SafeMode_AllowsStandardRatingsAndBlocksExplicitAndRPlus()
    {
        EnsureServicesRegistered();
        var prev = Settings.ContentFilter;
        try
        {
            Settings.ContentFilter = ContentFilterMode.Safe;
            Assert.False(ContentFilter.IsHiddenBySetting("G - All Ages"));
            Assert.False(ContentFilter.IsHiddenBySetting("PG-13 - Teens 13 or older"));
            Assert.False(ContentFilter.IsHiddenBySetting("R - 17+ (violence & profanity)"));
            Assert.True(ContentFilter.IsHiddenBySetting("R+ - Mild Nudity"));
            Assert.True(ContentFilter.IsHiddenBySetting("Rx - Hentai"));

            Settings.ContentFilter = ContentFilterMode.Mature;
            Assert.False(ContentFilter.IsHiddenBySetting("R+ - Mild Nudity"));
            Assert.True(ContentFilter.IsHiddenBySetting("Rx - Hentai"));

            Settings.ContentFilter = ContentFilterMode.Unfiltered;
            Assert.False(ContentFilter.IsHiddenBySetting("Rx - Hentai"));
        }
        finally
        {
            Settings.ContentFilter = prev;
        }
    }
}
