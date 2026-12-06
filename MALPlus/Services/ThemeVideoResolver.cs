using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using MALPlus.XShared.Utils;

namespace MALPlus.Services;

/// <summary>
///     Where a theme video came from.
/// </summary>
public enum ThemeSource
{
    None,
    AnimeThemes,
    YouTube,
    YouTubeSearch
}

/// <summary>
///     Everything needed to resolve one OP/ED.
/// </summary>
public sealed record ThemeRequest(
    int MalId,
    bool IsOpening,
    int Sequence,
    string Query,
    string Song,
    string Text,
    List<AnimeThemesHelper.ThemeVideo> Preloaded = null);

/// <summary>
///     The URL to play, plus enough information for the page to explain a fallback.
/// </summary>
public sealed record ThemeResolution(
    string Url,
    ThemeSource Source,
    string Reason,
    bool IsFallback);

/// <summary>
///     Single entry point for OP/ED resolution.
/// </summary>
/// <remarks>
///     AnimeThemes first, YouTube second, YouTube search results last. The caller always gets a
///     URL: a block, timeout, empty entry or a missing match is a reason to fall back, not a dead
///     end. <see cref="ResolveAsync"/> never throws for a lookup failure.
/// </remarks>
public static class ThemeVideoResolver
{
    private const int AnimeThemesTimeoutMs = 8000;

    /// <summary>Debug-only: forces the YouTube path so the fallback can be tested while AnimeThemes works.</summary>
    public static bool ForceYouTubeFallback;

    public static async Task<ThemeResolution> ResolveAsync(
        ThemeRequest request,
        bool skipAnimeThemes = false,
        int animeThemesTimeoutMs = AnimeThemesTimeoutMs)
    {
        if (request == null)
            return new ThemeResolution(null, ThemeSource.None, "no_request", false);

        var query = string.IsNullOrWhiteSpace(request.Query)
            ? (string.IsNullOrWhiteSpace(request.Text) ? request.Song : request.Text)
            : request.Query;
        if (string.IsNullOrWhiteSpace(query))
            query = "Anime theme";

        if (!skipAnimeThemes && !ForceYouTubeFallback && request.MalId > 0)
        {
            var lookup = await GetThemesWithTimeoutAsync(request.MalId, animeThemesTimeoutMs);
            var themes = lookup.Themes ?? new List<AnimeThemesHelper.ThemeVideo>();
            if (themes.Count > 0)
            {
                var match = AnimeThemesHelper.FindMatch(
                    themes,
                    request.IsOpening,
                    request.Sequence,
                    query,
                    request.Song,
                    request.Text);
                if (!string.IsNullOrEmpty(match?.Url))
                    return new ThemeResolution(match.Url, ThemeSource.AnimeThemes, lookup.Failure ?? "ok", false);

                return await ResolveYouTubeAsync(query, "no_match");
            }

            return await ResolveYouTubeAsync(query, lookup.Failure ?? "empty");
        }

        return await ResolveYouTubeAsync(
            query,
            ForceYouTubeFallback ? "forced_fallback" : skipAnimeThemes ? "skip_animethemes" : "no_mal_id");
    }

    public static async Task<ThemeResolution> ResolveAlternativeAsync(ThemeRequest request, string failedUrl)
    {
        if (request == null || request.MalId <= 0)
            return new ThemeResolution(null, ThemeSource.None, "no_request", false);

        var lookup = await GetThemesWithTimeoutAsync(request.MalId, AnimeThemesTimeoutMs);
        var themes = lookup.Themes ?? new List<AnimeThemesHelper.ThemeVideo>();
        var wantedType = request.IsOpening ? "OP" : "ED";
        var failed = string.IsNullOrWhiteSpace(failedUrl) ? null : Uri.UnescapeDataString(failedUrl.Trim());

        var candidate = themes
            .Where(t => !string.IsNullOrEmpty(t.Url) &&
                        string.Equals(t.Type, wantedType, StringComparison.OrdinalIgnoreCase) &&
                        t.Sequence == Math.Max(1, request.Sequence) &&
                        (failed == null || !string.Equals(Uri.UnescapeDataString(t.Url.Trim()), failed, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(t => t.Resolution == 720)
            .ThenBy(t => t.Size > 0 ? t.Size : long.MaxValue)
            .ThenByDescending(t => t.Resolution)
            .FirstOrDefault();

        if (!string.IsNullOrEmpty(candidate?.Url))
            return new ThemeResolution(candidate.Url, ThemeSource.AnimeThemes, "alternative_file", true);

        return new ThemeResolution(null, ThemeSource.None, lookup.Failure ?? "no_alternative", false);
    }

    private static async Task<AnimeThemesHelper.ThemeLookupResult> GetThemesWithTimeoutAsync(
        int malId,
        int timeoutMs)
    {
        try
        {
            var lookupTask = AnimeThemesHelper.GetThemesDetailedAsync(malId);
            var completed = await Task.WhenAny(lookupTask, Task.Delay(timeoutMs));
            if (completed == lookupTask)
                return await lookupTask;
            return new AnimeThemesHelper.ThemeLookupResult { Failure = "timeout" };
        }
        catch (Exception ex)
        {
            return new AnimeThemesHelper.ThemeLookupResult
            {
                Failure = $"exception:{ex.GetType().Name}"
            };
        }
    }

    private static async Task<ThemeResolution> ResolveYouTubeAsync(string query, string reason)
    {
        try
        {
            var videoId = await VideoWebViewHelper.SearchYouTubeVideoId(query);
            if (!string.IsNullOrEmpty(videoId))
            {
                return new ThemeResolution(
                    $"https://www.youtube.com/watch?v={videoId}",
                    ThemeSource.YouTube,
                    reason,
                    true);
            }
        }
        catch (Exception ex)
        {
            reason += $":youtube_exception:{ex.GetType().Name}";
        }

        var search = "https://www.youtube.com/results?search_query=" + WebUtility.UrlEncode(query);
        return new ThemeResolution(search, ThemeSource.YouTubeSearch, reason + ":no_video_id", true);
    }
}