using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.Discovery
{
    /// <summary>
    ///     Local, per-account history for the Today's Pick hero. Locks the chosen pick for the
    ///     current local calendar day (rolling over at 00:00 local time) so pull-to-refresh and
    ///     re-opening Discover on the same day keep the same pick, while skipping titles shown
    ///     in the past 30 days on subsequent days.
    /// </summary>
    public static class TodayPickCache
    {
        private const int DefaultCooldownDays = 30;
        private const int MaxHistory = 100;

        private static string NormalizeUser(string user) =>
            string.IsNullOrWhiteSpace(user) ? "anon" : user.Trim().ToLowerInvariant();

        private static string HistoryKey(string user) => $"TodayPickHistory_{NormalizeUser(user)}";

        private static string DailyLockKey(string user) => $"TodayPickCurrent_{NormalizeUser(user)}";

        private static string CurrentLocalDay() =>
            DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string CurrentUser => Credentials.UserName;

        private static List<(int Id, DateTime Utc)> Load(string user)
        {
            var entries = new List<(int Id, DateTime Utc)>();
            var raw = ResourceLocator.ApplicationDataService[HistoryKey(user)] as string;
            if (string.IsNullOrWhiteSpace(raw))
                return entries;

            foreach (var token in raw.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = token.Split(':');
                if (parts.Length < 2)
                    continue;
                if (!int.TryParse(parts[0], out var id) || id <= 0)
                    continue;
                if (!long.TryParse(parts[1], out var ticks))
                    continue;
                entries.Add((id, new DateTime(ticks, DateTimeKind.Utc)));
            }

            return entries;
        }

        private static void Save(string user, List<(int Id, DateTime Utc)> entries)
        {
            var raw = string.Join("|", entries.Select(e => $"{e.Id}:{e.Utc.Ticks}"));
            ResourceLocator.ApplicationDataService[HistoryKey(user)] = raw;
        }

        private static bool IsOnCooldown(List<(int Id, DateTime Utc)> history, int id, int days, DateTime now)
        {
            var entry = history.FirstOrDefault(e => e.Id == id);
            if (entry.Id <= 0)
                return false;
            return (now - entry.Utc).TotalDays < days;
        }

        public static bool IsOnCooldown(int id, int days = DefaultCooldownDays, string user = null)
        {
            if (id <= 0)
                return false;
            return IsOnCooldown(Load(user ?? CurrentUser), id, days, DateTime.UtcNow);
        }

        public static int GetLockedPickIdForToday(string user = null)
        {
            var raw = ResourceLocator.ApplicationDataService[DailyLockKey(user ?? CurrentUser)] as string;
            if (string.IsNullOrWhiteSpace(raw))
                return 0;

            var parts = raw.Split(':');
            if (parts.Length != 2)
                return 0;

            if (!string.Equals(parts[0], CurrentLocalDay(), StringComparison.Ordinal))
                return 0;

            return int.TryParse(parts[1], out var id) && id > 0 ? id : 0;
        }

        public static void Record(int id, string user = null)
        {
            if (id <= 0)
                return;

            var key = user ?? CurrentUser;

            // Never overwrite today's lock with a different pick: competing
            // load emissions (provisional cached vs fresh racing in the same
            // session) used to record a second pick 40ms after the first and
            // flip the hero mid-day.
            var existing = GetLockedPickIdForToday(key);
            if (existing > 0 && existing != id)
                return;
            ResourceLocator.ApplicationDataService[DailyLockKey(key)] = $"{CurrentLocalDay()}:{id}";

            var entries = Load(key);
            entries.RemoveAll(e => e.Id == id);
            entries.Add((id, DateTime.UtcNow));
            if (entries.Count > MaxHistory)
                entries.RemoveRange(0, entries.Count - MaxHistory);
            Save(key, entries);
        }

        public static DiscoveryItem Select(
            IReadOnlyList<DiscoveryItem> items,
            int days = DefaultCooldownDays,
            string user = null)
        {
            if (items == null || items.Count == 0)
                return null;

            var effectiveUser = user ?? CurrentUser;
            var lockedId = GetLockedPickIdForToday(effectiveUser);
            if (lockedId > 0)
            {
                // Locked for today but absent from this candidate batch (e.g.
                // a provisional cached emission racing the fresh build):
                // stay silent this round instead of picking a rival title,
                // which a caller could then record over today's lock.
                return items.FirstOrDefault(i => i != null && i.Id == lockedId);
            }

            var history = Load(effectiveUser);
            var now = DateTime.UtcNow;
            var seen = new HashSet<int>();

            foreach (var item in items)
            {
                if (item == null || item.Id <= 0 || !seen.Add(item.Id))
                    continue;
                if (!IsOnCooldown(history, item.Id, days, now))
                    return item;
            }

            // Everything is on cooldown: fall back to the least recently shown candidate.
            DiscoveryItem fallback = null;
            var oldest = DateTime.MaxValue;
            foreach (var item in items)
            {
                if (item == null || item.Id <= 0)
                    continue;
                var entry = history.FirstOrDefault(e => e.Id == item.Id);
                var when = entry.Id > 0 ? entry.Utc : DateTime.MinValue;
                if (when < oldest)
                {
                    oldest = when;
                    fallback = item;
                }
            }

            return fallback ?? items.FirstOrDefault(i => i != null && i.Id > 0);
        }

        public static void Clear(string user = null)
        {
            var effectiveUser = user ?? CurrentUser;
            ResourceLocator.ApplicationDataService[HistoryKey(effectiveUser)] = null;
            ResourceLocator.ApplicationDataService[DailyLockKey(effectiveUser)] = null;
        }

        public static IReadOnlyList<(int Id, DateTime Utc)> History(string user = null) =>
            Load(user ?? CurrentUser);

#if DEBUG
        /// <summary>
        ///     Debug-only simulation of N consecutive days. It never touches the real history;
        ///     the smoke runner uses it to prove that N different picks can be produced.
        /// </summary>
        public static List<DiscoveryItem> Simulate(
            IReadOnlyList<DiscoveryItem> candidates,
            int count,
            int days = DefaultCooldownDays,
            string user = null)
        {
            var result = new List<DiscoveryItem>();
            if (candidates == null || candidates.Count == 0 || count <= 0)
                return result;

            var history = new List<(int Id, DateTime Utc)>();
            var now = DateTime.UtcNow;
            var seen = new HashSet<int>();

            for (var i = 0; i < count; i++)
            {
                var pick = SelectFrom(candidates, history, days, now.AddDays(-(count - i)), seen);
                if (pick == null)
                    break;

                result.Add(pick);
                history.RemoveAll(e => e.Id == pick.Id);
                history.Add((pick.Id, now.AddDays(-(count - i))));
            }

            return result;
        }

        private static DiscoveryItem SelectFrom(
            IReadOnlyList<DiscoveryItem> items,
            List<(int Id, DateTime Utc)> history,
            int days,
            DateTime now,
            HashSet<int> seen)
        {
            foreach (var item in items)
            {
                if (item == null || item.Id <= 0 || !seen.Add(item.Id))
                    continue;
                if (!IsOnCooldown(history, item.Id, days, now))
                    return item;
            }

            DiscoveryItem fallback = null;
            var oldest = DateTime.MaxValue;
            foreach (var item in items)
            {
                if (item == null || item.Id <= 0)
                    continue;
                var entry = history.FirstOrDefault(e => e.Id == item.Id);
                var when = entry.Id > 0 ? entry.Utc : DateTime.MinValue;
                if (when < oldest)
                {
                    oldest = when;
                    fallback = item;
                }
            }

            if (fallback == null)
                return null;

            seen.Add(fallback.Id);
            return fallback;
        }
#endif
    }
}