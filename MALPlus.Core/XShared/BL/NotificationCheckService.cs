using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Notifications;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    public sealed class WidgetAiringItem
    {
        public int MalId { get; set; }
        public string Title { get; set; }
        public string ImgUrl { get; set; }
        public int Episode { get; set; }
        public long AirTimestampUtcSeconds { get; set; }
        public string DayLabel { get; set; }
        public string TimeLabel { get; set; }
        public bool IsToday { get; set; }
        public bool IsInList { get; set; }
    }

    public sealed class WidgetAiringSnapshot
    {
        public long UpdatedAtUtcSeconds { get; set; }
        public bool IsUserList { get; set; }
        public List<WidgetAiringItem> Items { get; set; } = new List<WidgetAiringItem>();
    }

    public sealed class WidgetWatchingItem
    {
        public int MalId { get; set; }
        public string Title { get; set; }
        public string ImgUrl { get; set; }
        public int WatchedEpisodes { get; set; }
        public int TotalEpisodes { get; set; }
        public int BehindCount { get; set; }
    }

    public sealed class WidgetWatchingSnapshot
    {
        public long UpdatedAtUtcSeconds { get; set; }
        public List<WidgetWatchingItem> Items { get; set; } = new List<WidgetWatchingItem>();
    }

    public static class NotificationCheckService
    {
        public const string WidgetCacheFile = "widget_airing.json";
        public const string WatchingWidgetCacheFile = "widget_watching.json";
        private const string AiringNotifiedKey = "NotifiedAiringEpisodes";
        private const int MaxStoredIds = 200;

        private static readonly SemaphoreSlim CheckLock = new SemaphoreSlim(1, 1);

        public static Action OnWidgetDataUpdated { get; set; }

        /// <summary>
        ///     Clears the first-run seed flags for the active user so the next check records
        ///     current unread MAL notifications and airing items silently without emitting old alerts.
        /// </summary>
        public static void ResetSeedsForCurrentUser()
        {
            var userKey = (Credentials.UserName ?? "guest").ToLowerInvariant();
            ResourceLocator.ApplicationDataService[$"ReadNotificationsSeeded_{userKey}"] = "0";
            ResourceLocator.ApplicationDataService[$"{AiringNotifiedKey}Seeded_{userKey}"] = "0";
        }

        public static async Task<List<NotificationAlert>> CheckAndCollectAlertsAsync(bool forceAiringRefresh = false)
        {
            await CheckLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var alerts = new List<NotificationAlert>();
                var enabledTypes = Settings.EnabledNotificationTypes;

                // 1. Ensure airing info is loaded & update widget snapshot
                try
                {
                    await ResourceLocator.AiringInfoProvider.Init(cacheOnly: !forceAiringRefresh, force: forceAiringRefresh).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("NotificationCheck", "AiringInfoProvider.Init failed: " + ex.Message);
                }

                // Ensure user anime library is available if authenticated
                var storage = ResourceLocator.AnimeLibraryDataStorage;
                if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName) &&
                    (storage.AllLoadedAuthAnimeItems == null || storage.AllLoadedAuthAnimeItems.Count == 0))
                {
                    try
                    {
                        await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        CoreLog.Warn("NotificationCheck", "Library load failed: " + ex.Message);
                    }
                }

                await RefreshWidgetSnapshotAsync().ConfigureAwait(false);

                if (!Settings.EnableNotifications)
                    return alerts;

                // 2. Check MAL account notifications
                var userKey = (Credentials.UserName ?? "guest").ToLowerInvariant();
                var nonAiringMask = enabledTypes & ~MalNotificationsTypes.NowAiring;
                if (Credentials.Authenticated && nonAiringMask != 0)
                {
                    try
                    {
                        var malNotifications = await MalNotificationsQuery.GetNotifications().ConfigureAwait(false);
                        if (malNotifications != null)
                        {
                            var seenKey = $"ReadNotifications_{userKey}";
                            var seedKey = $"ReadNotificationsSeeded_{userKey}";
                            var isSeeded = string.Equals(ResourceLocator.ApplicationDataService[seedKey] as string, "1", StringComparison.Ordinal);
                            var seenIds = LoadSeenSet(seenKey);
                            var changed = false;
                            var newMalAlerts = new List<NotificationAlert>();

                            foreach (var n in malNotifications)
                            {
                                if (n == null || n.IsRead || string.IsNullOrWhiteSpace(n.Id))
                                    continue;
                                if (!seenIds.Add(n.Id))
                                    continue;

                                changed = true;
                                if (!isSeeded || (enabledTypes & n.Type) == 0)
                                    continue;

                                newMalAlerts.Add(new NotificationAlert
                                {
                                    Key = "mal_" + n.Id,
                                    Title = string.IsNullOrWhiteSpace(n.Header) ? "MAL+ Notification" : n.Header,
                                    Body = string.IsNullOrWhiteSpace(n.Content) ? "Tap to view in Notifications Hub" : n.Content,
                                    DeepLink = "malplus://notifications",
                                    ImageUrl = n.ImgUrl,
                                    Type = n.Type
                                });
                            }

                            if (!isSeeded)
                                ResourceLocator.ApplicationDataService[seedKey] = "1";

                            if (changed)
                                SaveSeenSet(seenKey, seenIds);

                            if (newMalAlerts.Count > 3)
                            {
                                alerts.Add(new NotificationAlert
                                {
                                    Key = "mal_summary_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                                    Title = $"{newMalAlerts.Count} new MAL notifications",
                                    Body = newMalAlerts[0].Title + " and more. Tap to open Notifications Hub.",
                                    DeepLink = "malplus://notifications",
                                    Type = newMalAlerts[0].Type
                                });
                            }
                            else
                            {
                                alerts.AddRange(newMalAlerts);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        CoreLog.Warn("NotificationCheck", "MAL notifications fetch failed: " + ex.Message);
                    }
                }

                // 3. Check Airing episode notifications for user's Watching / PlanToWatch anime
                if ((enabledTypes & MalNotificationsTypes.NowAiring) != 0)
                {
                    try
                    {
                        var airingAlerts = CollectAiringAlerts(userKey);
                        alerts.AddRange(airingAlerts);
                    }
                    catch (Exception ex)
                    {
                        CoreLog.Warn("NotificationCheck", "Airing alerts check failed: " + ex.Message);
                    }
                }

                return alerts;
            }
            finally
            {
                CheckLock.Release();
            }
        }

        public static async Task RefreshWidgetSnapshotAsync()
        {
            try
            {
                var airing = ResourceLocator.AiringInfoProvider;
                var storage = ResourceLocator.AnimeLibraryDataStorage;
                var userItems = storage?.AllLoadedAuthAnimeItems?
                    .Where(x => x != null && (x.MyStatus == AnimeStatus.Watching ||
                                              (Settings.CalendarIncludePlanned && x.MyStatus == AnimeStatus.PlanToWatch)))
                    .ToList();

                var isUserList = userItems != null && userItems.Count > 0;
                var candidateIds = isUserList
                    ? userItems.Select(x => x.Id).Distinct().ToList()
                    : airing.GetAllAiringIds().Take(60).ToList();

                var titleById = isUserList
                    ? userItems.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Title)
                    : new Dictionary<int, string>();

                var imgById = isUserList
                    ? userItems.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().ImgUrl)
                    : new Dictionary<int, string>();

                var nowLocal = DateTime.Now;
                var todayLocal = nowLocal.Date;
                var items = new List<WidgetAiringItem>();

                foreach (var malId in candidateIds)
                {
                    if (!airing.TryGetEntry(malId, out var entry) || entry == null)
                        continue;

                    DateTime? airUtc = null;
                    if (airing.TryGetDeclaredNextAirDate(malId, out var declaredUtc))
                        airUtc = declaredUtc.Kind == DateTimeKind.Utc ? declaredUtc : DateTime.SpecifyKind(declaredUtc, DateTimeKind.Utc);
                    else if (airing.TryGetNextAirDate(malId, todayLocal, out var nextDate))
                        airUtc = nextDate.Kind == DateTimeKind.Local
                            ? nextDate.ToUniversalTime()
                            : DateTime.SpecifyKind(nextDate, DateTimeKind.Utc);

                    if (!airUtc.HasValue)
                        continue;

                    var airLocal = airUtc.Value.ToLocalTime();
                    if (airLocal < todayLocal || airLocal > todayLocal.AddDays(7))
                        continue;

                    int ep;
                    if (!airing.TryGetNextEpisodeNumber(malId, out ep))
                    {
                        airing.TryGetCurrentEpisode(malId, out var airedEp, airLocal);
                        ep = airedEp > 0 ? airedEp + 1 : 0;
                    }
                    var displayEp = ep > 0 ? ep : 1;

                    var title = titleById.TryGetValue(malId, out var t) && !string.IsNullOrWhiteSpace(t)
                        ? t
                        : entry.Title;
                    var img = imgById.TryGetValue(malId, out var im) && !string.IsNullOrWhiteSpace(im)
                        ? im
                        : entry.ImgUrl;

                    var isToday = airLocal.Date == todayLocal;
                    var dayLabel = isToday
                        ? "Today"
                        : airLocal.Date == todayLocal.AddDays(1)
                            ? "Tomorrow"
                            : airLocal.ToString("ddd", CultureInfo.InvariantCulture);

                    items.Add(new WidgetAiringItem
                    {
                        MalId = malId,
                        Title = title ?? $"Anime #{malId}",
                        ImgUrl = img,
                        Episode = displayEp,
                        AirTimestampUtcSeconds = new DateTimeOffset(airUtc.Value, TimeSpan.Zero).ToUnixTimeSeconds(),
                        DayLabel = dayLabel,
                        TimeLabel = airLocal.ToString("HH:mm", CultureInfo.InvariantCulture),
                        IsToday = isToday,
                        IsInList = isUserList
                    });
                }

                var ordered = items
                    .OrderBy(x => x.AirTimestampUtcSeconds)
                    .Take(25)
                    .ToList();

                var snapshot = new WidgetAiringSnapshot
                {
                    UpdatedAtUtcSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    IsUserList = isUserList,
                    Items = ordered
                };

                await ResourceLocator.DataCacheService.SaveData(snapshot, WidgetCacheFile, string.Empty).ConfigureAwait(false);
                await RefreshWatchingWidgetSnapshotAsync().ConfigureAwait(false);
                OnWidgetDataUpdated?.Invoke();
            }
            catch (Exception ex)
            {
                CoreLog.Warn("NotificationCheck", "RefreshWidgetSnapshotAsync failed: " + ex.Message);
            }
        }

        public static int GetBehindCount(int malId, int watchedEpisodes)
        {
            try
            {
                var airing = ResourceLocator.AiringInfoProvider;
                if (airing != null && airing.TryGetCurrentEpisode(malId, out var airedEp) && airedEp > watchedEpisodes)
                    return airedEp - watchedEpisodes;
            }
            catch { }
            return 0;
        }

        public static async Task RefreshWatchingWidgetSnapshotAsync()
        {
            try
            {
                var storage = ResourceLocator.AnimeLibraryDataStorage;
                var watching = storage?.AllLoadedAuthAnimeItems?
                    .Where(x => x != null && x.MyStatus == AnimeStatus.Watching)
                    .Select(x => new
                    {
                        Item = x,
                        Behind = GetBehindCount(x.Id, x.MyEpisodes)
                    })
                    .OrderByDescending(x => x.Behind > 0)
                    .ThenByDescending(x => x.Behind)
                    .ThenByDescending(x => x.Item.LastWatched)
                    .Take(20)
                    .Select(x => new WidgetWatchingItem
                    {
                        MalId = x.Item.Id,
                        Title = x.Item.Title ?? $"Anime #{x.Item.Id}",
                        ImgUrl = x.Item.ImgUrl,
                        WatchedEpisodes = x.Item.MyEpisodes,
                        TotalEpisodes = x.Item.AllEpisodes,
                        BehindCount = x.Behind
                    })
                    .ToList() ?? new List<WidgetWatchingItem>();

                var snapshot = new WidgetWatchingSnapshot
                {
                    UpdatedAtUtcSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Items = watching
                };

                await ResourceLocator.DataCacheService.SaveData(snapshot, WatchingWidgetCacheFile, string.Empty).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CoreLog.Warn("NotificationCheck", "RefreshWatchingWidgetSnapshotAsync failed: " + ex.Message);
            }
        }

        public static async Task<bool> TryIncrementWatchedEpisodeAsync(int malId)
        {
            try
            {
                var storage = ResourceLocator.AnimeLibraryDataStorage;
                if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName) &&
                    (storage.AllLoadedAuthAnimeItems == null || storage.AllLoadedAuthAnimeItems.Count == 0))
                {
                    await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false).ConfigureAwait(false);
                }

                var item = storage?.AllLoadedAuthAnimeItems?.FirstOrDefault(x => x != null && x.Id == malId);
                var vm = item?.ViewModel;
                if (vm == null)
                    return false;

                var nextEp = vm.MyEpisodes + 1;
                if (vm.AllEpisodes > 0 && nextEp > vm.AllEpisodes)
                    return false;

                vm.MyEpisodes = nextEp;
                if (vm.AllEpisodes > 0 && nextEp >= vm.AllEpisodes)
                    vm.MyStatus = AnimeStatus.Completed;

                var response = await new AnimeUpdateQuery(vm).GetRequestResponse().ConfigureAwait(false);
                await RefreshWatchingWidgetSnapshotAsync().ConfigureAwait(false);
                OnWidgetDataUpdated?.Invoke();
                return !string.IsNullOrEmpty(response);
            }
            catch (Exception ex)
            {
                CoreLog.Warn("NotificationCheck", "TryIncrementWatchedEpisodeAsync failed: " + ex.Message);
                return false;
            }
        }

        private static List<NotificationAlert> CollectAiringAlerts(string userKey)
        {
            var alerts = new List<NotificationAlert>();
            var storage = ResourceLocator.AnimeLibraryDataStorage;
            var watching = storage?.AllLoadedAuthAnimeItems?
                .Where(x => x != null && x.MyStatus == AnimeStatus.Watching)
                .ToList();

            if (watching == null || watching.Count == 0)
                return alerts;

            var airing = ResourceLocator.AiringInfoProvider;
            var seenKey = $"{AiringNotifiedKey}_{userKey}";
            var seedKey = $"{AiringNotifiedKey}Seeded_{userKey}";
            var isSeeded = string.Equals(ResourceLocator.ApplicationDataService[seedKey] as string, "1", StringComparison.Ordinal);
            var seenAiring = LoadSeenSet(seenKey);
            var changed = false;

            var nowUtc = DateTime.UtcNow;
            var offsetHours = Settings.AiringNotificationOffset;
            // Allow 12h lookback so Doze/OEM job deferral never silently drops an aired episode.
            var windowStartUtc = nowUtc.AddHours(-12);
            var windowEndUtc = nowUtc.AddHours(Math.Max(0, offsetHours)).AddMinutes(30);

            var todayInZone = CalendarTimeZone.ToZone(nowUtc, CalendarTimeZone.Resolved).Date;
            foreach (var item in watching)
            {
                if (!airing.TryGetDeclaredNextAirDate(item.Id, out var airUtc))
                {
                    if (!airing.TryGetEpisodeOnLocalDay(item.Id, todayInZone, out airUtc, out var hasEntry) || !hasEntry)
                        continue;
                }

                if (airUtc < windowStartUtc || airUtc > windowEndUtc)
                    continue;

                int ep;
                if (!airing.TryGetNextEpisodeNumber(item.Id, out ep))
                {
                    airing.TryGetCurrentEpisode(item.Id, out var airedEp, airUtc.ToLocalTime());
                    ep = airedEp > 0 ? airedEp + 1 : 0;
                }
                var episodeNum = ep > 0 ? ep : item.MyEpisodes + 1;
                var key = $"{item.Id}:{episodeNum}";
                if (!seenAiring.Add(key))
                    continue;

                changed = true;
                if (!isSeeded)
                    continue;

                var airLocal = airUtc.ToLocalTime();
                var whenText = airUtc <= nowUtc
                    ? $"Episode {episodeNum} is out now!"
                    : $"Episode {episodeNum} airs at {airLocal:HH:mm}";

                alerts.Add(new NotificationAlert
                {
                    Key = "air_" + key,
                    Title = item.Title ?? $"Anime #{item.Id}",
                    Body = whenText,
                    DeepLink = $"malplus://animedetails?id={item.Id}&manga=false",
                    ImageUrl = item.ImgUrl,
                    Type = MalNotificationsTypes.NowAiring,
                    MalId = item.Id,
                    Episode = episodeNum
                });
            }

            if (!isSeeded)
                ResourceLocator.ApplicationDataService[seedKey] = "1";

            if (changed)
                SaveSeenSet(seenKey, seenAiring);

            return alerts;
        }

        private static HashSet<string> LoadSeenSet(string key)
        {
            var raw = ResourceLocator.ApplicationDataService[key] as string;
            if (string.IsNullOrWhiteSpace(raw))
                return new HashSet<string>(StringComparer.Ordinal);
            return new HashSet<string>(
                raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.Ordinal);
        }

        private static void SaveSeenSet(string key, HashSet<string> set)
        {
            var list = set.Count > MaxStoredIds
                ? set.Skip(set.Count - MaxStoredIds)
                : set;
            ResourceLocator.ApplicationDataService[key] = string.Join(";", list);
        }
    }
}
