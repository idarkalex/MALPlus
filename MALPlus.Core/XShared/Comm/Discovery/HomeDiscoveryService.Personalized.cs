using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.Discovery
{
    public static partial class HomeDiscoveryService
    {
        public static async Task<UserTasteProfile> BuildOrLoadTasteProfileAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyList<AnimeItemAbstraction> mangaLibrary,
            bool forceRefresh,
            CancellationToken ct)
        {
            var tag = CurrentCacheTag();
            var cacheKey = $"taste_profile_{tag}";

            var seenAnimeIds = new List<int>();
            var plannedAnimeIds = new List<int>();
            var seenSet = new HashSet<int>();

            if (animeLibrary != null)
            {
                foreach (var a in animeLibrary)
                {
                    if (a == null || a.MalId <= 0 || !seenSet.Add(a.MalId))
                        continue;

                    if (a.EntryData is AnimeLibraryItemData d && d.MyStatus == AnimeStatus.PlanToWatch)
                        plannedAnimeIds.Add(a.MalId);
                    else
                        seenAnimeIds.Add(a.MalId);
                }
            }

            var orderedExcludeIds = new List<int>(seenAnimeIds.Count + plannedAnimeIds.Count);
            orderedExcludeIds.AddRange(seenAnimeIds);
            orderedExcludeIds.AddRange(plannedAnimeIds);
            var excludeFingerprint = ComputeIdFingerprint(seenSet);

            if (!forceRefresh)
            {
                try
                {
                    var cached = await DataCache.RetrieveData<HomeCacheEnvelope<UserTasteProfile>>(cacheKey, CacheFolder, 1);
                    if (cached?.Payload != null &&
                        (DateTime.UtcNow - cached.FetchedUtc).TotalHours < ProfileTtlHours &&
                        cached.Payload.ExcludeIds?.Count == orderedExcludeIds.Count &&
                        cached.Payload.ExcludeFingerprint == excludeFingerprint)
                    {
                        return cached.Payload;
                    }
                }
                catch { }
            }

            var profile = new UserTasteProfile
            {
                GeneratedUtc = DateTime.UtcNow,
                UserKey = tag,
                HasLibrary = animeLibrary != null && animeLibrary.Count > 0,
                ExcludeFingerprint = excludeFingerprint,
                ExcludeIds = orderedExcludeIds
            };

            if (!profile.HasLibrary)
                return profile;

            var scoredSamples = new List<(int MalId, string Title, int Score, double TasteWeight, double AnchorWeight, DateTime LastWatched)>();

            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;

                if (d.MyStatus == AnimeStatus.PlanToWatch)
                    continue;

                if (d.MyStatus == AnimeStatus.Dropped || (d.MyScore > 0 && d.MyScore <= 5))
                {
                    double negWeight = d.MyScore > 0 && d.MyScore <= 4 ? -2.5 : -1.5;
                    scoredSamples.Add((d.MalId, d.Title ?? abs.Title, (int)d.MyScore, negWeight, 0, d.LastWatched));
                    continue;
                }

                double tasteWeight = 0;
                double anchorWeight = 0;

                if (d.MyScore >= 9)
                {
                    tasteWeight = 3.0;
                    anchorWeight = d.MyScore * 3.2;
                }
                else if (d.MyScore >= 8)
                {
                    tasteWeight = 2.2;
                    anchorWeight = d.MyScore * 2.8;
                }
                else if (d.MyScore >= 6)
                {
                    tasteWeight = 0.8;
                    anchorWeight = d.MyScore * 1.6;
                }
                else if (d.IsRewatching || d.MyStatus == AnimeStatus.Completed)
                {
                    tasteWeight = 1.6;
                    anchorWeight = 20;
                }
                else if (d.MyStatus == AnimeStatus.Watching && d.MyEpisodes >= 2)
                {
                    tasteWeight = 1.1;
                    // A show barely started says very little about taste, so the anchor weight
                    // grows with how much of it was actually seen instead of a flat 15.
                    var progress = d.AllEpisodes > 0
                        ? Math.Min(1.0, (double)d.MyEpisodes / d.AllEpisodes)
                        : 0.35;
                    anchorWeight = 9 + (6 * progress);
                }

                if (anchorWeight > 0 &&
                    d.LastWatched >= MinValidLastWatchedUtc &&
                    d.LastWatched > DateTime.UtcNow.AddDays(-60) &&
                    (d.MyStatus != AnimeStatus.Watching ||
                     d.AllEpisodes <= 0 ||
                     d.MyEpisodes >= Math.Max(4, d.AllEpisodes * 0.25)))
                    anchorWeight += 4;

                if (tasteWeight != 0 || anchorWeight > 0)
                    scoredSamples.Add((d.MalId, d.Title ?? abs.Title, (int)d.MyScore, tasteWeight, anchorWeight, d.LastWatched));
            }

            var byFranchise = new Dictionary<string, RecommendationAnchor>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in scoredSamples.Where(x => x.AnchorWeight > 0))
            {
                var key = GetFranchiseKey(s.Title);
                if (string.IsNullOrEmpty(key))
                    key = s.MalId.ToString(CultureInfo.InvariantCulture);
                if (!byFranchise.TryGetValue(key, out var existing) || s.AnchorWeight > existing.Weight)
                {
                    byFranchise[key] = new RecommendationAnchor
                    {
                        MalId = s.MalId,
                        Title = s.Title,
                        Score = s.Score,
                        Weight = (int)Math.Round(s.AnchorWeight)
                    };
                }
            }
            profile.Anchors = byFranchise.Values
                .OrderByDescending(a => a.Weight)
                .Take(24)
                .ToList();

            var sampleSet = scoredSamples
                .Where(x => x.TasteWeight > 0)
                .OrderByDescending(x => x.TasteWeight)
                .ThenByDescending(x => x.LastWatched)
                .Take(24)
                .Concat(scoredSamples
                    .Where(x => x.TasteWeight < 0)
                    .OrderBy(x => x.TasteWeight)
                    .Take(15))
                .ToList();

            var detailsById = new Dictionary<int, AnimeGeneralDetailsData>();
            var studioIdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var missingIds = new List<int>();
            var libById = new Dictionary<int, AnimeLibraryItemData>();
            if (animeLibrary != null)
            {
                foreach (var abs in animeLibrary)
                {
                    if (abs?.EntryData is AnimeLibraryItemData d && d.MalId > 0 && !libById.ContainsKey(d.MalId))
                        libById[d.MalId] = d;
                }
            }

            // Use Genres/Studios already carried by MAL v2 library entries before touching
            // up to 39 individual mal_details_* disk files or Tenrai batch endpoints.
            var needDiskIds = new List<int>();
            foreach (var sample in sampleSet)
            {
                if (libById.TryGetValue(sample.MalId, out var libData) &&
                    ((libData.Genres?.Count ?? 0) > 0 || (libData.Studios?.Count ?? 0) > 0))
                {
                    detailsById[sample.MalId] = new AnimeGeneralDetailsData
                    {
                        MalId = sample.MalId,
                        Id = sample.MalId,
                        Title = libData.Title,
                        Genres = libData.Genres,
                        Studios = libData.Studios
                    };
                }
                else
                {
                    needDiskIds.Add(sample.MalId);
                }
            }

            var cacheReads = needDiskIds.Select(async malId =>
            {
                try
                {
                    var cached = await DataCache.RetrieveAnimeSearchResultsData(malId.ToString(CultureInfo.InvariantCulture), true).ConfigureAwait(false);
                    return (malId, cached);
                }
                catch
                {
                    return (malId, (AnimeGeneralDetailsData)null);
                }
            }).ToList();

            foreach (var (malId, cached) in await Task.WhenAll(cacheReads).ConfigureAwait(false))
            {
                if (cached != null && ((cached.Genres?.Count ?? 0) > 0 || (cached.Studios?.Count ?? 0) > 0))
                    detailsById[malId] = cached;
                else
                    missingIds.Add(malId);
            }

            for (int i = 0; i < missingIds.Count && !ct.IsCancellationRequested; i += 25)
            {
                var chunk = missingIds.Skip(i).Take(25).ToList();
                var fetched = await BatchFetchFullDetailsAsync(chunk, studioIdMap);
                foreach (var kv in fetched)
                    detailsById[kv.Key] = kv.Value;
            }

            var genrePosCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var genreNegCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var studioPosCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var sample in sampleSet)
            {
                if (!detailsById.TryGetValue(sample.MalId, out var details) || details == null)
                    continue;

                if (details.Genres != null && details.Genres.Count > 0)
                {
                    if (sample.TasteWeight > 0 && !profile.AnchorPrimaryGenres.ContainsKey(sample.MalId))
                        profile.AnchorPrimaryGenres[sample.MalId] = details.Genres[0];

                    foreach (var g in details.Genres)
                    {
                        if (string.IsNullOrWhiteSpace(g))
                            continue;
                        profile.GenreWeights[g] = (profile.GenreWeights.TryGetValue(g, out var cur) ? cur : 0) + sample.TasteWeight;
                        if (sample.TasteWeight > 0)
                            genrePosCounts[g] = (genrePosCounts.TryGetValue(g, out var pc) ? pc : 0) + 1;
                        else
                            genreNegCounts[g] = (genreNegCounts.TryGetValue(g, out var nc) ? nc : 0) + 1;
                    }
                }

                if (details.Themes != null)
                {
                    foreach (var t in details.Themes)
                    {
                        if (string.IsNullOrWhiteSpace(t))
                            continue;
                        profile.ThemeWeights[t] = (profile.ThemeWeights.TryGetValue(t, out var cur) ? cur : 0) + sample.TasteWeight;
                    }
                }

                if (details.Studios != null)
                {
                    foreach (var st in details.Studios)
                    {
                        if (string.IsNullOrWhiteSpace(st))
                            continue;
                        profile.StudioWeights[st] = (profile.StudioWeights.TryGetValue(st, out var cur) ? cur : 0) + sample.TasteWeight;
                        if (sample.TasteWeight > 0)
                            studioPosCounts[st] = (studioPosCounts.TryGetValue(st, out var spc) ? spc : 0) + 1;
                    }
                }
            }

            foreach (var kv in studioIdMap)
                profile.StudioIds[kv.Key] = kv.Value;

            foreach (var kv in profile.GenreWeights.OrderByDescending(k => k.Value))
            {
                if (!GenreLookup.TryGetValue(kv.Key.Trim(), out var enumVal))
                    continue;
                if (!ContentFilter.AllowsGenre(enumVal))
                    continue;

                var pos = genrePosCounts.TryGetValue(kv.Key, out var pc) ? pc : 0;
                var neg = genreNegCounts.TryGetValue(kv.Key, out var nc) ? nc : 0;

                if (kv.Value > 1.5 && profile.TopGenres.Count < 4)
                {
                    profile.TopGenres.Add(new GenreAffinityEntry
                    {
                        GenreId = (int)enumVal,
                        Name = kv.Key,
                        Weight = kv.Value,
                        PositiveHits = pos,
                        NegativeHits = neg
                    });
                }
                else if (kv.Value <= -2.5 && neg >= 2 && pos <= 1 && profile.AvoidGenreIds.Count < 4)
                {
                    profile.AvoidGenreIds.Add((int)enumVal);
                }
            }

            foreach (var kv in profile.StudioWeights.Where(k => k.Value >= 2.0).OrderByDescending(k => k.Value))
            {
                profile.StudioIds.TryGetValue(kv.Key, out var studioId);
                if (studioId <= 0)
                    continue;

                profile.TopStudios.Add(new StudioAffinityEntry
                {
                    StudioId = studioId,
                    Name = kv.Key,
                    Weight = kv.Value,
                    PositiveHits = studioPosCounts.TryGetValue(kv.Key, out var spc) ? spc : 0
                });

                if (profile.TopStudios.Count >= 6)
                    break;
            }

            profile.TopStudio = profile.StudioWeights
                .Where(k => k.Value >= 4.0)
                .OrderByDescending(k => k.Value)
                .Select(k => k.Key)
                .FirstOrDefault();

            try
            {
                await DataCache.SaveData(new HomeCacheEnvelope<UserTasteProfile>
                {
                    FetchedUtc = DateTime.UtcNow,
                    Payload = profile
                }, cacheKey, CacheFolder);
            }
            catch { }

            return profile;
        }

        internal static List<RecommendationAnchor> BuildFastAnchorsFromLibrary(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            out Dictionary<int, string> primaryGenres)
        {
            if (animeLibrary == null || animeLibrary.Count == 0)
            {
                primaryGenres = new Dictionary<int, string>();
                return new List<RecommendationAnchor>();
            }
            var entries = animeLibrary
                .Select(a => a?.EntryData as AnimeLibraryItemData)
                .Where(d => d != null);
            return BuildFastAnchorsFromEntries(entries, out primaryGenres);
        }

        internal static List<RecommendationAnchor> BuildFastAnchorsFromEntries(
            IEnumerable<AnimeLibraryItemData> entries,
            out Dictionary<int, string> primaryGenres)
        {
            primaryGenres = new Dictionary<int, string>();
            if (entries == null)
                return new List<RecommendationAnchor>();

            var byFranchise = new Dictionary<string, RecommendationAnchor>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in entries)
            {
                if (d == null || d.MalId <= 0)
                    continue;
                if (d.MyStatus == AnimeStatus.PlanToWatch || d.MyStatus == AnimeStatus.Dropped)
                    continue;
                if (d.MyScore > 0 && d.MyScore <= 5)
                    continue;

                double anchorWeight = 0;
                if (d.MyScore >= 9) anchorWeight = d.MyScore * 3.2;
                else if (d.MyScore >= 8) anchorWeight = d.MyScore * 2.8;
                else if (d.MyScore >= 6) anchorWeight = d.MyScore * 1.6;
                else if (d.IsRewatching || d.MyStatus == AnimeStatus.Completed) anchorWeight = 20;
                else if (d.MyStatus == AnimeStatus.Watching && d.MyEpisodes >= 2)
                {
                    var progress = d.AllEpisodes > 0 ? Math.Min(1.0, (double)d.MyEpisodes / d.AllEpisodes) : 0.35;
                    anchorWeight = 9 + (6 * progress);
                }
                if (anchorWeight <= 0)
                    continue;

                if (d.Genres != null && d.Genres.Count > 0 && !string.IsNullOrWhiteSpace(d.Genres[0]))
                    primaryGenres[d.MalId] = d.Genres[0];

                var key = GetFranchiseKey(d.Title);
                if (string.IsNullOrEmpty(key))
                    key = d.MalId.ToString(CultureInfo.InvariantCulture);
                if (!byFranchise.TryGetValue(key, out var existing) || anchorWeight > existing.Weight)
                {
                    byFranchise[key] = new RecommendationAnchor
                    {
                        MalId = d.MalId,
                        Title = d.Title,
                        Score = (int)d.MyScore,
                        Weight = (int)Math.Round(anchorWeight)
                    };
                }
            }

            return byFranchise.Values.OrderByDescending(a => a.Weight).Take(24).ToList();
        }

        private static async Task<HomePersonalizedResult> BuildOrLoadPersonalizedRailsAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            Action<List<DiscoveryItem>> onForYouReady,
            CancellationToken ct,
            Action<HomeRail> onAnchorRailReady = null,
            bool skipCacheRead = false)
        {
            var tag = CurrentCacheTag();
            var dayKey = CurrentDayKey();
            var cacheKey = $"personalized_{dayKey}_{tag}";
            sequelGate ??= DiscoverySequelGate.Empty;

            if (!skipCacheRead)
            {
                // Daily-locked picks stay unchanged across manual pull-to-refresh and roll over once at 0:00 local time
                try
                {
                    var cached = await DataCache.RetrieveData<HomeCacheEnvelope<HomePersonalizedResult>>(cacheKey, CacheFolder, 1);
                    if (cached?.Payload != null && (DateTime.UtcNow - cached.FetchedUtc).TotalHours < DailyRailTtlHours)
                    {
                        FilterOutLibrary(cached.Payload.ForYouItems, excludeIds);
                        sequelGate.Filter(cached.Payload.ForYouItems);
                        foreach (var r in cached.Payload.AnchorRails)
                        {
                            FilterOutLibrary(r.Items, excludeIds);
                            sequelGate.Filter(r.Items);
                        }
                        onForYouReady?.Invoke(cached.Payload.ForYouItems);
                        return cached.Payload;
                    }
                }
                catch { }
            }

            var buildSw = System.Diagnostics.Stopwatch.StartNew();
            var res = new HomePersonalizedResult();
            var anchors = profile.Anchors ?? new List<RecommendationAnchor>();
            if (anchors.Count == 0)
                return res;

            var dayRng = new Random(ComputeDailySeed(tag));

            // Pick 5 anchors across distinct primary genres so Picked For You isn't locked onto 1-2 genres
            var chosenAnchors = SelectDiverseDailyAnchors(anchors, profile.AnchorPrimaryGenres, dayRng, count: 5);

            var perAnchorPools = new Dictionary<int, (RecommendationAnchor Anchor, List<(DiscoveryItem Item, int Votes)> Pool)>();
            var merged = new Dictionary<int, (DiscoveryItem Item, double RawScore, List<RecommendationAnchor> HitAnchors)>();

            // Query all 5 anchors concurrently (TenraiClient spaces departures automatically)
            var anchorSw = System.Diagnostics.Stopwatch.StartNew();
            var anchorTasks = chosenAnchors.Select(async anchor =>
            {
                if (ct.IsCancellationRequested)
                    return (Anchor: anchor, Recs: (Dictionary<int, (DiscoveryItem Item, int Votes)>)null);
                var recs = await ReadAnchorRecommendationsAsync(anchor.MalId, ct);
                return (Anchor: anchor, Recs: recs);
            }).ToList();

            // Collect anchors as they finish instead of waiting for the slowest one:
            // a single hung recommendations endpoint (20s HttpClient timeout) used to
            // hold Today's Pick hostage behind Task.WhenAll even with four anchors
            // already in. Proceed with a soft deadline once enough pool exists; the
            // abandoned tasks are harmless (ReadAnchorRecommendationsAsync never throws).
            var anchorResults = new List<(RecommendationAnchor Anchor, Dictionary<int, (DiscoveryItem Item, int Votes)> Recs)>();
            var pendingAnchors = new List<Task<(RecommendationAnchor Anchor, Dictionary<int, (DiscoveryItem Item, int Votes)> Recs)>>(anchorTasks);
            while (pendingAnchors.Count > 0)
            {
                var completed = await Task.WhenAny(pendingAnchors);
                pendingAnchors.Remove(completed);
                anchorResults.Add(await completed);
                if (pendingAnchors.Count == 0)
                    break;

                var elapsed = anchorSw.ElapsedMilliseconds;
                if (elapsed > 3500 && anchorResults.Count >= 3 && anchorResults.Sum(r => r.Recs?.Count ?? 0) >= 50)
                    break;
                if (elapsed > 8000 && anchorResults.Any(r => r.Recs?.Count > 0))
                    break;
            }
            var anchorMs = anchorSw.ElapsedMilliseconds;
            foreach (var result in anchorResults)
            {
                var anchor = result.Anchor;
                var recs = result.Recs;
                if (recs == null || recs.Count == 0)
                    continue;

                var list = new List<(DiscoveryItem Item, int Votes)>();
                foreach (var pair in recs)
                {
                    var item = pair.Value.Item;
                    var votes = Math.Max(1, pair.Value.Votes);
                    if (excludeIds.Contains(item.Id) || string.IsNullOrEmpty(item.ImgUrl) || string.IsNullOrEmpty(item.Title))
                        continue;
                    if (IsNonWatchableCandidate(item))
                        continue;
                    // Cheap title pass first: it keeps obvious later seasons out of the candidate
                    // pool before the batch enrichment spends a slot on them. Relations refine it
                    // once the full payload arrives.
                    if (sequelGate.IsBlocked(item))
                        continue;

                    list.Add((item, votes));
                    var contrib = Math.Log10(votes + 1.0) * (anchor.Weight / 10.0) * 6.0;
                    if (merged.TryGetValue(item.Id, out var existing))
                    {
                        if (!existing.HitAnchors.Any(a => a.MalId == anchor.MalId))
                            existing.HitAnchors.Add(anchor);
                        merged[item.Id] = (existing.Item, existing.RawScore + contrib, existing.HitAnchors);
                    }
                    else
                    {
                        merged[item.Id] = (item, contrib, new List<RecommendationAnchor> { anchor });
                    }
                }

                perAnchorPools[anchor.MalId] = (anchor, list.OrderByDescending(x => x.Votes).ToList());
            }

            if (merged.Count == 0)
                return res;

            // Take top 25 so enrichment finishes in ONE single batch request instead of 2
            var candidatePool = merged.Values
                .OrderByDescending(x => x.HitAnchors.Count)
                .ThenByDescending(x => x.RawScore)
                .Take(25)
                .ToList();

            var enrichMap = await BatchFetchFullDetailsAsync(candidatePool.Select(c => c.Item.Id).ToList(), null);
            if (buildSw.ElapsedMilliseconds > 1000)
                CoreLog.Warn("Perf", $"personalized-build total={buildSw.ElapsedMilliseconds}ms anchors={anchorMs}ms chosen={chosenAnchors.Count} done={anchorResults.Count} merged={merged.Count} pool={candidatePool.Count}");

            var anchorFranchiseKeys = new HashSet<string>(
                chosenAnchors.Select(a => GetFranchiseKey(a.Title)).Where(k => !string.IsNullOrEmpty(k)),
                StringComparer.OrdinalIgnoreCase);

            var scored = new List<(DiscoveryItem Item, double FinalScore)>();
            foreach (var entry in candidatePool)
            {
                var item = entry.Item;
                var fKey = GetFranchiseKey(item.Title);
                if (!string.IsNullOrEmpty(fKey) && anchorFranchiseKeys.Contains(fKey))
                    continue;

                if (enrichMap.TryGetValue(item.Id, out var full) && full != null)
                    MergeFullMetadata(item, full);

                if (IsNonWatchableCandidate(item))
                    continue;

                // Now that the full payload may have supplied PrequelIds, check the exact
                // predecessor rather than only the title marker.
                if (sequelGate.IsBlocked(item))
                    continue;

                double score = entry.RawScore;
                if (entry.HitAnchors.Count > 1)
                    score += (entry.HitAnchors.Count - 1) * 14.0;
                if (item.Score > 0)
                    score += item.Score * 2.2;

                var (affinity, _) = ComputeProfileAffinity(profile, item, enrichMap.TryGetValue(item.Id, out var f2) ? f2 : null);
                score += affinity;

                if (affinity <= -4.5 && entry.HitAnchors.Count == 1)
                    continue;

                item.ReasonBadge = null;
                item.Subtitle = null;

                scored.Add((item, score));
            }

            // Two-pass diversity selection: cap any single primary genre at 5 items in Picked For You
            const int maxPerPrimaryGenre = 5;
            var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var seenFranchises = new HashSet<string>(anchorFranchiseKeys, StringComparer.OrdinalIgnoreCase);
            var addedIds = new HashSet<int>();
            var ranked = scored.OrderByDescending(x => x.FinalScore).ToList();

            foreach (var pair in ranked)
            {
                var fk = GetFranchiseKey(pair.Item.Title);
                if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                    continue;

                var primaryGenre = pair.Item.Genres?.FirstOrDefault();
                if (!string.IsNullOrEmpty(primaryGenre) &&
                    genreCounts.TryGetValue(primaryGenre, out var cnt) && cnt >= maxPerPrimaryGenre)
                    continue;

                if (!string.IsNullOrEmpty(fk))
                    seenFranchises.Add(fk);
                if (!string.IsNullOrEmpty(primaryGenre))
                    genreCounts[primaryGenre] = (genreCounts.TryGetValue(primaryGenre, out var cur) ? cur : 0) + 1;

                res.ForYouItems.Add(pair.Item);
                addedIds.Add(pair.Item.Id);
                if (res.ForYouItems.Count >= 20)
                    break;
            }

            if (res.ForYouItems.Count < 16)
            {
                foreach (var pair in ranked)
                {
                    if (addedIds.Contains(pair.Item.Id))
                        continue;
                    var fk = GetFranchiseKey(pair.Item.Title);
                    if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                        continue;
                    if (!string.IsNullOrEmpty(fk))
                        seenFranchises.Add(fk);

                    res.ForYouItems.Add(pair.Item);
                    addedIds.Add(pair.Item.Id);
                    if (res.ForYouItems.Count >= 20)
                        break;
                }
            }

            // Publish Today's Pick & Picked For You immediately without waiting for anchor rail details
            onForYouReady?.Invoke(res.ForYouItems);

            // Build up to 2 dedicated "Because you liked <Show>" rails, rotating daily across anchors
            var heroUsedIds = new HashSet<int>(res.ForYouItems.Take(5).Select(x => x.Id));
            var anchorRailCandidates = chosenAnchors.OrderBy(_ => dayRng.Next()).ToList();
            var usedAnchorGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int anchorRailsAdded = 0;

            // Prefer anchors from different genres between Rail 1 and Rail 2
            for (int pass = 0; pass < 2 && anchorRailsAdded < 2; pass++)
            {
                foreach (var anchor in anchorRailCandidates)
                {
                    if (anchorRailsAdded >= 2)
                        break;
                    if (res.AnchorRails.Any(r => r.Id == $"anchor_{anchor.MalId}"))
                        continue;
                    if (!perAnchorPools.TryGetValue(anchor.MalId, out var ap) || ap.Pool.Count < 3)
                        continue;

                    var anchorGenre = profile.AnchorPrimaryGenres != null &&
                                      profile.AnchorPrimaryGenres.TryGetValue(anchor.MalId, out var ag)
                        ? ag
                        : null;
                    if (pass == 0 && !string.IsNullOrEmpty(anchorGenre) && usedAnchorGenres.Contains(anchorGenre))
                        continue;

                    var railItems = new List<DiscoveryItem>();
                    var missingRailIds = new List<int>();

                    foreach (var cand in ap.Pool)
                    {
                        if (heroUsedIds.Contains(cand.Item.Id) && railItems.Count < 3)
                            continue;
                        if (sequelGate.IsBlocked(cand.Item))
                            continue;
                        var fk = GetFranchiseKey(cand.Item.Title);
                        // One shared franchise set across Picked For You and every anchor rail, so a
                        // franchise can never reappear in a later rail just because the rail reset
                        // its own local set.
                        if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                            continue;
                        if (!string.IsNullOrEmpty(fk))
                            seenFranchises.Add(fk);

                        var clone = CloneItem(cand.Item);
                        if (enrichMap.TryGetValue(clone.Id, out var full) && full != null)
                            MergeFullMetadata(clone, full);
                        else
                            missingRailIds.Add(clone.Id);

                        clone.ReasonBadge = null;
                        clone.Subtitle = null;
                        railItems.Add(clone);
                        if (railItems.Count >= 18)
                            break;
                    }

                    // Paint the rail provisionally now (title gate + whatever full
                    // metadata the Picked For You batch already brought), like the
                    // hero pick: waiting for the relations batch and the missing-
                    // details fetch left these rails arriving seconds after
                    // everything else on a cold build. They are filtered again
                    // below once relations land.
                    sequelGate.Filter(railItems);
                    HomeRail provisionalRail = null;
                    if (railItems.Count >= 3)
                    {
                        if (!string.IsNullOrEmpty(anchorGenre))
                            usedAnchorGenres.Add(anchorGenre);
                        provisionalRail = new HomeRail
                        {
                            Id = $"anchor_{anchor.MalId}",
                            Title = $"Because you liked {anchor.Title}",
                            Subtitle = null,
                            AccentHex = anchorRailsAdded == 0 ? "#EC4899" : "#06B6D4",
                            Items = railItems
                        };
                        res.AnchorRails.Add(provisionalRail);
                        onAnchorRailReady?.Invoke(provisionalRail);
                        anchorRailsAdded++;
                    }

                    // The first candidates may not have been part of the 25 enriched for
                    // Picked For You. Fetch their exact relations now, copy them onto the
                    // clones already painted, and filter again: a relation that only
                    // arrives here can still turn a provisional candidate into a blocked
                    // sequel, which is exactly what the repaint below is for.
                    if (!ct.IsCancellationRequested)
                    {
                        await sequelGate.PrepareAsync(
                            ap.Pool.Take(24).Select(x => x.Item).ToList(), ct);
                        var poolById = ap.Pool.ToDictionary(x => x.Item.Id, x => x.Item);
                        foreach (var ri in railItems)
                        {
                            if (ri.PrequelIds == null &&
                                poolById.TryGetValue(ri.Id, out var poolItem) &&
                                poolItem.PrequelIds != null)
                                ri.PrequelIds = poolItem.PrequelIds;
                        }
                    }
                    var countBeforeRelations = railItems.Count;
                    sequelGate.Filter(railItems);

                    if (missingRailIds.Count > 0 && !ct.IsCancellationRequested)
                    {
                        var extra = await BatchFetchFullDetailsAsync(missingRailIds.Take(20).ToList(), null);
                        foreach (var ri in railItems)
                        {
                            if (extra.TryGetValue(ri.Id, out var f) && f != null)
                                MergeFullMetadata(ri, f);
                        }
                        // A relation that only arrived with the second batch can still
                        // turn an accepted candidate into a blocked sequel.
                        sequelGate.Filter(railItems);
                    }

                    if (provisionalRail != null && railItems.Count != countBeforeRelations)
                        onAnchorRailReady?.Invoke(provisionalRail);
                }
            }

            try
            {
                var envelope = new HomeCacheEnvelope<HomePersonalizedResult>
                {
                    FetchedUtc = DateTime.UtcNow,
                    Payload = res
                };
                await DataCache.SaveData(envelope, cacheKey, CacheFolder);
                await DataCache.SaveData(envelope, $"personalized_latest_{tag}", CacheFolder);
            }
            catch { }

            return res;
        }

        private static List<RecommendationAnchor> SelectDiverseDailyAnchors(
            List<RecommendationAnchor> anchors,
            Dictionary<int, string> primaryGenres,
            Random dayRng,
            int count)
        {
            // Weighted daily shuffle of the whole anchor set. A hard "weight >= maxWeight - 4"
            // tier kept locking the rail onto the same two or three heavy hitters every day;
            // weighting instead lets lower anchors rotate in without turning the rail random.
            var orderedPool = WeightedShuffle(anchors, dayRng);

            var chosen = new List<RecommendationAnchor>();
            var chosenIds = new HashSet<int>();
            var usedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // First pass: one anchor per primary genre, so the two "Because you liked" rails
            // and Picked For You are not all about the same genre.
            foreach (var a in orderedPool)
            {
                if (chosen.Count >= count)
                    break;
                var genre = primaryGenres != null && primaryGenres.TryGetValue(a.MalId, out var g) ? g : null;
                if (!string.IsNullOrEmpty(genre) && usedGenres.Contains(genre))
                    continue;
                chosen.Add(a);
                chosenIds.Add(a.MalId);
                if (!string.IsNullOrEmpty(genre))
                    usedGenres.Add(genre);
            }

            // Second pass: fill the remaining slots without the genre constraint.
            foreach (var a in orderedPool)
            {
                if (chosen.Count >= count)
                    break;
                if (chosenIds.Add(a.MalId))
                    chosen.Add(a);
            }

            return chosen;
        }

        /// <summary>
        ///     Efraimidis–Spirakis weighted shuffle: every anchor can be drawn, heavier ones
        ///     more often, and the same daily seed produces the same order for the whole day.
        /// </summary>
        private static List<RecommendationAnchor> WeightedShuffle(List<RecommendationAnchor> anchors, Random rng)
        {
            if (anchors == null || anchors.Count == 0)
                return new List<RecommendationAnchor>();

            var minWeight = anchors.Min(a => a.Weight);
            var offset = minWeight <= 0 ? 1.0 - minWeight : 1.0;

            return anchors
                .Select(a =>
                {
                    var weight = Math.Max(0.6, a.Weight + offset);
                    var key = Math.Pow(rng.NextDouble(), 1.0 / weight);
                    return (Anchor: a, Key: key);
                })
                .OrderByDescending(x => x.Key)
                .Select(x => x.Anchor)
                .ToList();
        }

        private static string BuildAnchorCardSubtitle(DiscoveryItem item, int votes)
        {
            if (item.Genres != null && item.Genres.Count > 0)
            {
                return item.Score > 0
                    ? $"{item.Genres[0]} · {item.Score:0.0}"
                    : string.Join(" · ", item.Genres.Take(2));
            }
            if (item.Score > 0)
                return $"{item.Score:0.0}{(item.Year > 0 ? " · " + item.Year : "")}";
            return votes > 0 ? $"{votes} community picks" : "Recommended";
        }

        private static (double Score, string MatchedStudio) ComputeProfileAffinity(
            UserTasteProfile profile,
            DiscoveryItem item,
            AnimeGeneralDetailsData full)
        {
            if (profile == null)
                return (0, null);

            double sum = 0;
            var genres = full?.Genres ?? item.Genres;
            if (genres != null)
            {
                foreach (var g in genres)
                {
                    if (profile.GenreWeights.TryGetValue(g, out var w))
                        sum += Math.Max(-4.0, Math.Min(6.0, w * 0.45));
                }
            }

            if (full?.Themes != null)
            {
                foreach (var t in full.Themes)
                {
                    if (profile.ThemeWeights.TryGetValue(t, out var w))
                        sum += Math.Max(-3.0, Math.Min(4.0, w * 0.35));
                }
            }

            string bestStudio = null;
            double bestStudioBoost = 0;
            var studios = full?.Studios ?? item.Studios;
            if (studios != null)
            {
                foreach (var s in studios)
                {
                    if (profile.StudioWeights.TryGetValue(s, out var w) && w > 0)
                    {
                        var boost = Math.Min(6.0, w * 0.55);
                        sum += boost;
                        if (boost > bestStudioBoost)
                        {
                            bestStudioBoost = boost;
                            bestStudio = s;
                        }
                    }
                }
            }

            return (sum, bestStudioBoost >= 2.0 ? bestStudio : null);
        }

        private static async Task<Dictionary<int, (DiscoveryItem Item, int Votes)>> ReadAnchorRecommendationsAsync(int malId, CancellationToken ct)
        {
            try
            {
                var raw = await TenraiClient.GetRawJsonAsync($"anime/{malId}/recommendations", ct);
                if (string.IsNullOrEmpty(raw))
                    return null;

                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return null;

                var result = new Dictionary<int, (DiscoveryItem, int)>();
                foreach (var entry in data.EnumerateArray())
                {
                    try
                    {
                        if (!entry.TryGetProperty("entry", out var inner))
                            continue;
                        var item = DiscoveryRandomQuery.ParseCatalogEntry(inner, false);
                        if (item == null)
                            continue;
                        var votes = entry.TryGetProperty("votes", out var v) && v.ValueKind == JsonValueKind.Number
                            ? v.GetInt32()
                            : 0;
                        result[item.Id] = (item, votes);
                    }
                    catch { }
                }
                return result;
            }
            catch
            {
                return null;
            }
        }
    }
}
