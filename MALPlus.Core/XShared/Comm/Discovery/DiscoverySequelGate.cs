using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Discovery
{
    /// <summary>
    ///     Decides whether a later instalment may be recommended. A sequel only makes sense once the
    ///     reader has actually seen the instalment right before it, so this gate keeps the MAL ids
    ///     of everything watched and matches them against Tenrai's <c>Prequel</c> relations. For
    ///     entries whose relations are not known yet, the title itself provides a season/part index
    ///     as a fallback.
    /// </summary>
    public sealed class DiscoverySequelGate
    {
        private static readonly Regex YearRegex =
            new Regex(@"\s*[\(\[]\s*(?:19|20)\d{2}\s*[\)\]]", RegexOptions.Compiled);

        private static readonly Regex SeasonWordRegex =
            new Regex(@"(?i)\bseason\s*(\d{1,2})\b", RegexOptions.Compiled);

        private static readonly Regex NthSeasonRegex =
            new Regex(@"(?i)\b(\d{1,2})(?:st|nd|rd|th)\s+season\b", RegexOptions.Compiled);

        private static readonly Regex PartRegex =
            new Regex(@"(?i)\b(?:part|cour)\s*(\d{1,2})\b", RegexOptions.Compiled);

        private static readonly Regex RomanRegex =
            new Regex(@"(?:^|[\s:\-–—])(VIII|VII|III|II|IX|IV|VI|V|X)(?=$|[\s:\-–—(])",
                RegexOptions.Compiled);

        private static readonly Regex TrailingNumberRegex =
            new Regex(@"\s([2-9])$", RegexOptions.Compiled);

        private static readonly Regex FinalSeasonRegex =
            new Regex(@"(?i)\bfinal\s+season\b", RegexOptions.Compiled);

        private readonly HashSet<int> _watchedIds = new HashSet<int>();
        private readonly HashSet<Instalment> _watchedInstalments = new HashSet<Instalment>();

        /// <summary>An empty gate: nothing is known to be watched, so only title fallbacks apply.</summary>
        public static DiscoverySequelGate Empty { get; } = new DiscoverySequelGate();

        /// <summary>True when the caller actually handed over a non-empty library.</summary>
        public bool HasLibrary { get; private set; }

        public IReadOnlyCollection<int> WatchedIds => _watchedIds;

        private DiscoverySequelGate()
        {
        }

        /// <summary>
        ///     Builds the gate from the current library. The watched set is deliberately derived
        ///     here instead of from a cached taste profile: progress and status can change while the
        ///     profile cache stays valid, and a stale set is exactly what lets later seasons through.
        /// </summary>
        public static DiscoverySequelGate FromLibrary(IReadOnlyList<AnimeItemAbstraction> library)
        {
            var gate = new DiscoverySequelGate();
            if (library == null || library.Count == 0)
                return gate;

            gate.HasLibrary = true;
            foreach (var abstraction in library)
            {
                var data = abstraction?.EntryData;
                if (data == null)
                    continue;

                var malId = data.MalId > 0 ? data.MalId : abstraction.MalId;
                if (malId <= 0)
                    continue;

                if (data.MyStatus == AnimeStatus.Dropped || data.MyStatus == AnimeStatus.PlanToWatch)
                    continue;

                var countsAsWatched = data.MyStatus == AnimeStatus.Completed
                    || data.IsRewatching
                    || ((data.MyStatus == AnimeStatus.Watching || data.MyStatus == AnimeStatus.OnHold)
                        && data.MyEpisodes >= 1);
                if (!countsAsWatched)
                    continue;

                gate._watchedIds.Add(malId);

                var title = data.Title ?? abstraction.Title;
                var info = ParseInstalment(title);
                if (!string.IsNullOrEmpty(info.Key))
                    gate._watchedInstalments.Add(info);
            }

            return gate;
        }

        public bool IsWatched(int malId) => malId > 0 && _watchedIds.Contains(malId);

        /// <summary>
        ///     True when the candidate must stay out of discovery. Relations win when they are
        ///     known: a later instalment needs at least one watched immediate prequel. Without
        ///     relations, the title's season/part marker is the fallback.
        /// </summary>
        public bool IsBlocked(DiscoveryItem item)
        {
            if (item == null || item.IsManga)
                return false;

            // Already in the watched set: never recommend it back to the reader.
            if (IsWatched(item.Id))
                return true;

            if (item.PrequelIds is { Count: > 0 })
            {
                // A known main prequel must be watched first.
                var blocked = !item.PrequelIds.Any(IsWatched);
                if (blocked)
                    CoreLog.Info("DiscoverySequelGate", 
                        $"gate: block {item.Id} '{item.Title}' prequels=[{string.Join(",", item.PrequelIds)}] watched={_watchedIds.Count}");
                return blocked;
            }

            // No main prequel known (none, or only side stories): fall back to the title marker so
            // "Show 2nd Season" still needs the first season even when MAL only lists an OVA.
            var byTitle = IsBlockedByTitle(item.Title);
            if (byTitle)
                CoreLog.Info("DiscoverySequelGate", 
                    $"gate: block {item.Id} '{item.Title}' by title (no relations) watched={_watchedIds.Count}");
            return byTitle;
        }

        public void Filter(List<DiscoveryItem> items)
        {
            if (items == null || items.Count == 0)
                return;
            items.RemoveAll(IsBlocked);
        }

        /// <summary>
        ///     Fills <see cref="DiscoveryItem.PrequelIds" /> for items that do not have it yet.
        ///     Personalized rails already request the full payload for their candidate pool; this
        ///     covers the rail pools that were not enriched, and the legacy Discover page.
        /// </summary>
        public async Task PrepareAsync(IReadOnlyList<DiscoveryItem> items, CancellationToken ct)
        {
            if (items == null || items.Count == 0)
                return;

            var pending = items
                .Where(i => i != null && !i.IsManga && i.Id > 0 && i.PrequelIds == null)
                .Select(i => i.Id)
                .Distinct()
                .ToList();
            if (pending.Count == 0)
                return;

            for (var offset = 0; offset < pending.Count; offset += 25)
            {
                if (ct.IsCancellationRequested)
                    return;

                var chunk = pending.Skip(offset).Take(25).ToList();
                var details = await HomeDiscoveryService.BatchFetchFullDetailsAsync(chunk, null)
                    .ConfigureAwait(false);
                if (details.Count == 0)
                    continue;

                foreach (var item in items)
                {
                    if (item == null || item.IsManga || item.PrequelIds != null)
                        continue;
                    if (details.TryGetValue(item.Id, out var full) && full?.PrequelIds != null)
                        item.PrequelIds = full.PrequelIds;
                }
            }
        }

        private bool IsBlockedByTitle(string title)
        {
            var info = ParseInstalment(title);
            if (string.IsNullOrEmpty(info.Key) || !info.HasMarker)
                return false;

            if (info.Part > 1)
            {
                return !_watchedInstalments.Contains(
                    new Instalment(info.Key, info.Season, info.Part - 1, false));
            }

            if (info.Season > 1)
            {
                return !_watchedInstalments.Any(w => w.Key == info.Key && w.Season == info.Season - 1);
            }

            if (info.IsFinalSeason)
            {
                // "Final Season" has no number to subtract from. Be conservative: it needs at
                // least a second season in the library; relations normally answer this precisely.
                return !_watchedInstalments.Any(w => w.Key == info.Key && w.Season >= 2);
            }

            return false;
        }

        private static Instalment ParseInstalment(string title)
        {
            var key = HomeDiscoveryService.GetFranchiseKey(title);
            if (string.IsNullOrEmpty(key))
                return default;

            var clean = YearRegex.Replace(title ?? string.Empty, " ");
            var isFinal = FinalSeasonRegex.IsMatch(clean);

            var season = 0;
            var part = 0;

            var seasonMatch = SeasonWordRegex.Match(clean);
            if (!seasonMatch.Success)
                seasonMatch = NthSeasonRegex.Match(clean);
            if (seasonMatch.Success)
                int.TryParse(seasonMatch.Groups[1].Value, out season);

            var partMatch = PartRegex.Match(clean);
            if (partMatch.Success)
                int.TryParse(partMatch.Groups[1].Value, out part);

            if (season <= 0)
            {
                var roman = RomanRegex.Match(clean);
                if (roman.Success)
                    season = RomanToNumber(roman.Groups[1].Value);
            }

            if (season <= 0 && part <= 0)
            {
                var trailing = TrailingNumberRegex.Match(clean);
                if (trailing.Success)
                    int.TryParse(trailing.Groups[1].Value, out season);
            }

            if (season <= 0)
                season = 1;
            if (part <= 0)
                part = 1;

            return new Instalment(key, season, part, isFinal);
        }

        private static int RomanToNumber(string roman)
        {
            switch (roman.ToUpperInvariant())
            {
                case "II": return 2;
                case "III": return 3;
                case "IV": return 4;
                case "V": return 5;
                case "VI": return 6;
                case "VII": return 7;
                case "VIII": return 8;
                case "IX": return 9;
                case "X": return 10;
                default: return 0;
            }
        }

        private readonly struct Instalment : IEquatable<Instalment>
        {
            public Instalment(string key, int season, int part, bool isFinalSeason)
            {
                Key = key ?? string.Empty;
                Season = season;
                Part = part;
                IsFinalSeason = isFinalSeason;
            }

            public string Key { get; }
            public int Season { get; }
            public int Part { get; }
            public bool IsFinalSeason { get; }

            public bool HasMarker => Season > 1 || Part > 1 || IsFinalSeason;

            public bool Equals(Instalment other) =>
                Season == other.Season &&
                Part == other.Part &&
                IsFinalSeason == other.IsFinalSeason &&
                string.Equals(Key, other.Key, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Instalment other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = Key.GetHashCode();
                    hash = (hash * 397) ^ Season;
                    hash = (hash * 397) ^ Part;
                    hash = (hash * 397) ^ (IsFinalSeason ? 1 : 0);
                    return hash;
                }
            }
        }
    }
}
