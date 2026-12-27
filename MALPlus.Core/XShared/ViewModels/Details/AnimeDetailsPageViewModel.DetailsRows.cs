using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        /// <summary>
        ///     The hero already prints the year, the episode count, the score, the status, the
        ///     media type and the next air countdown, so those never reach the tab. Premiered and
        ///     Aired are NOT in that list on purpose: the hero only has the start year, and the
        ///     season and the end date are things the hero does not say.
        /// </summary>
        private static readonly HashSet<string> HeroOwnedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Type", "Episodes", "Chapters", "Volumes", "Status", "Studios", "Studio",
            "Genre", "Genres", "Themes", "Theme", "Demographic", "Demographics", "Explicit Genres",
            "Alt. Titles", "Alternative", "Alternative Titles", "Synonyms", "Japanese", "English",
            "Score", "Rank", "Popularity", "Members", "Favorites", "Favourites",
            // Lives in the MAL section instead, next to the numbers it qualifies.
            "Scored by"
        };

        /// <summary>
        ///     The scrape and the structured payload call the same things different things. Both
        ///     reach this tab, so the label has to be canonicalised before the dedupe runs or the
        ///     same fact turns up twice under two names.
        /// </summary>
        private static string NormalizeRowLabel(string label)
        {
            switch (label.Trim())
            {
                case "Studios":
                case "Studio":
                    return "Studio";
                case "Producer":
                    return "Producers";
                case "Licensors":
                case "Licensor":
                    // Not its own row: an entry with no streaming list falls back to the licensors,
                    // and showing both would say the same thing twice.
                    return "";
                default:
                    return label.Trim();
            }
        }

        /// <summary>
        ///     Section order for the merged tab. Anything the scrape produced that is not named here
        ///     still gets shown, after the ones that are, in the order it arrived.
        /// </summary>
        private static readonly string[] DetailsRowOrder =
        {
            "Premiered", "Aired", "Published", "Duration", "Rating", "Broadcast", "Source",
            "Serialization", "Producers"
        };

        private void BuildDetailsRows(IEnumerable<Tuple<string, string>> information,
            IEnumerable<Tuple<string, string>> stats, string seasonFallback)
        {
            var rows = new List<Tuple<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string label, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var canonical = NormalizeRowLabel(label);
                if (string.IsNullOrEmpty(canonical)) return;
                if (HeroOwnedFields.Contains(canonical)) return;
                if (!seen.Add(canonical)) return;
                rows.Add(new Tuple<string, string>(canonical, value.Trim()));
            }

            var merged = new List<Tuple<string, string>>();
            merged.AddRange(information ?? Enumerable.Empty<Tuple<string, string>>());
            merged.AddRange(stats ?? Enumerable.Empty<Tuple<string, string>>());

            foreach (var label in DetailsRowOrder)
                foreach (var row in merged)
                    if (row.Item1.Equals(label, StringComparison.OrdinalIgnoreCase))
                        Add(row.Item1, row.Item2);

            bool hasPremiered = rows.Any(r => r.Item1.Equals("Premiered", StringComparison.OrdinalIgnoreCase));
            if (!hasPremiered && !string.IsNullOrWhiteSpace(seasonFallback))
            {
                seen.Add("Premiered");
                rows.Insert(0, new Tuple<string, string>("Premiered", seasonFallback.Trim()));
            }

            // Producers go here like everything else, and the Add helper drops them whenever
            // there is nothing to say. Studios/Authors already have their own chip section above,
            // and streaming/licensors are parsed but never shown.
            Add("Producers", ProducersText);

            foreach (var row in merged)
            {
                if (!AnimeMode && StudioChips.Count > 0 &&
                    (row.Item1.Equals("Author", StringComparison.OrdinalIgnoreCase) ||
                     row.Item1.Equals("Authors", StringComparison.OrdinalIgnoreCase)))
                    continue;
                Add(row.Item1, row.Item2);
            }

            bool hasAired = rows.Any(r => r.Item1.Equals("Aired", StringComparison.OrdinalIgnoreCase) ||
                                          r.Item1.Equals("Published", StringComparison.OrdinalIgnoreCase));
            if (!hasAired && !string.IsNullOrWhiteSpace(StartDate) && StartDate != "N/A" && StartDate != AnimeItemViewModel.InvalidStartEndDate)
            {
                var airedText = !string.IsNullOrWhiteSpace(EndDate) && EndDate != "N/A" && EndDate != AnimeItemViewModel.InvalidStartEndDate
                    ? $"{StartDate} to {EndDate}"
                    : $"{StartDate} to ?";
                rows.Add(new Tuple<string, string>(AnimeMode ? "Aired" : "Published", airedText));
            }

            DetailsRows.Clear();
            foreach (var row in rows)
                DetailsRows.Add(row);

            UpdateLastAiredInDetailsRows();
            UpdateUserDatesInDetailsRows();

            MalStatRows.Clear();
            if (_rankNumber > 0) MalStatRows.Add(new Tuple<string, string>("Rank", $"#{_rankNumber}"));
            if (_popularityNumber > 0) MalStatRows.Add(new Tuple<string, string>("Popularity", $"#{_popularityNumber}"));
            // Members and Favourites used to be printed compact ("188.2K") while the line next to
            // them printed the full scrape, so one block mixed precisions. Full numbers everywhere.
            if (_membersNumber > 0) MalStatRows.Add(new Tuple<string, string>("Members", _membersNumber.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            if (_favoritesNumber > 0) MalStatRows.Add(new Tuple<string, string>("Favorites", _favoritesNumber.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            var scoredBy = (stats ?? Enumerable.Empty<Tuple<string, string>>())
                .FirstOrDefault(r => r.Item1.Equals("Scored by", StringComparison.OrdinalIgnoreCase));
            if (scoredBy != null && !string.IsNullOrWhiteSpace(scoredBy.Item2))
                MalStatRows.Add(new Tuple<string, string>("Scored by", NormalizeCount(scoredBy.Item2)));
            RaisePropertyChanged(() => MalStatsVisible);
        }

        /// <summary>
        ///     The scrape can carry "26.189 users" ( MAL prints the group separator of the reader's
        ///     locale, and the app may also have been started in another one). Turn the count into
        ///     an invariant, grouped number, dropping the redundant "users" suffix: the row label
        ///     already says "Scored by".
        /// </summary>
        private static string NormalizeCount(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;
            var value = text.Trim();
            if (value.EndsWith(" users", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(0, value.Length - 6).Trim();
            // A plain count always round-trips under at least one of the two cultures.
            if (int.TryParse(value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.CurrentCulture, out var count) ||
                int.TryParse(value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out count))
                return count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return value;
        }

        private void UpdateLastAiredInDetailsRows()
        {
            var existing = DetailsRows.FirstOrDefault(r =>
                r.Item1.Equals("Last aired", StringComparison.OrdinalIgnoreCase) ||
                r.Item1.Equals("Last chapter", StringComparison.OrdinalIgnoreCase));
            if (existing != null)
                DetailsRows.Remove(existing);

            var isOngoing = !string.IsNullOrWhiteSpace(Status) &&
                (Status.IndexOf("Airing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 Status.IndexOf("Publishing", StringComparison.OrdinalIgnoreCase) >= 0);

            if (isOngoing && !string.IsNullOrWhiteSpace(LastAiredValue))
            {
                var label = AnimeMode ? "Last aired" : "Last chapter";
                var value = AnimeMode ? $"EP {LastAiredValue}" : $"Ch. {LastAiredValue}";
                DetailsRows.Insert(0, new Tuple<string, string>(label, value));
            }
        }

        public void UpdateUserDatesInDetailsRows()
        {
            UserDateRows.Clear();
            if (!AddAnimeVisibility)
            {
                // Both rows always shown for on-list entries (with "Not set" when
                // unset) so the dates are visible from outside the edit menu
                // on both platforms, and setting one updates the panel in place.
                UserDateRows.Add(new Tuple<string, string>(AnimeMode ? "Watched from" : "Read from",
                    string.IsNullOrWhiteSpace(MyStartDate) ? "Not set" : MyStartDate));
                UserDateRows.Add(new Tuple<string, string>(AnimeMode ? "Watched until" : "Read until",
                    string.IsNullOrWhiteSpace(MyEndDate) ? "Not set" : MyEndDate));
            }
            RaisePropertyChanged(() => UserDatesVisible);
        }

        private static string CleanMoreInfo(string moreInfo)
        {
            if (string.IsNullOrWhiteSpace(moreInfo))
                return "";
            // AniDB stamps its attribution on the block and it is never worth a line of our own.
            var text = Regex.Replace(moreInfo, @"\(Source:\s*[^)]+\)", "");
            text = Regex.Replace(text, @"\r\n?|\n", " ");
            text = Regex.Replace(text, @"\s{2,}", " ");
            return text.Trim();
        }

        private void FillGenreChips(AnimeGeneralDetailsData data)
        {
            var items = new List<DetailChipViewModel>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(IEnumerable<string> source)
            {
                foreach (var raw in source ?? Enumerable.Empty<string>())
                {
                    var value = Utils.Utilities.FirstCharToUpper(raw?.Trim() ?? "");
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    items.Add(new DetailChipViewModel(value, ResolveGenre(value)));
                }
            }

            Add(data.Themes);
            Add(data.Genres);
            Add(data.Demographics);
            Add(data.ExplicitGenres);
            GenreChips.ReplaceRange(items);
            FillStudioChips(data);
        }

        private void FillStudioChips(AnimeGeneralDetailsData data)
        {
            var items = new List<DetailChipViewModel>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (AnimeMode)
            {
                foreach (var raw in data.Studios ?? Enumerable.Empty<string>())
                {
                    var value = Utils.Utilities.FirstCharToUpper(raw?.Trim() ?? "");
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    items.Add(new DetailChipViewModel(value, studio: ResolveStudio(value)));
                }
            }
            else
            {
                foreach (var raw in data.Authors ?? Enumerable.Empty<string>())
                {
                    var value = raw?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    items.Add(new DetailChipViewModel(value));
                }
            }
            StudioChips.ReplaceRange(items);
            RaisePropertyChanged(() => StudiosSectionTitle);
            RaisePropertyChanged(() => StudiosVisible);
        }

        /// <summary>
        ///     Both enums spell their members without spaces or punctuation while MAL writes them
        ///     with, so "Martial Arts" has to meet <c>MartialArts</c> and "Sci-Fi" has to meet
        ///     <c>SciFi</c>. Comparing with the non letters dropped makes that a lookup instead of a
        ///     table of aliases, and a name that matches nothing simply stays a plain chip.
        /// </summary>
        private static string Normalize(string value)
            => new string((value ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        /// <summary>
    ///     MAL renamed several genres without renaming their ids, and the enum kept the original
    ///     spellings, so five names that come back from the API have no entry to match on their own:
    ///     Avant Garde against AvanteGarde, Shoujo Ai against GirlsLove, Shounen Ai against
    ///     BoysLove, Thriller against Suspense, and Erotica which the enum calls Erotica under a
    ///     different member. Left out they were showing as untappable chips while the search page,
    ///     which lists the enum, offered them.
    /// </summary>
    private static readonly Dictionary<string, string> GenreAliases = new(StringComparer.Ordinal)
    {
        ["avantgarde"] = nameof(AnimeGenreSearch.AvanteGarde),
        ["shoujoai"] = nameof(AnimeGenreSearch.GirlsLove),
        ["shounenai"] = nameof(AnimeGenreSearch.BoysLove),
        ["thriller"] = nameof(AnimeGenreSearch.Suspense),
        ["gourmet"] = nameof(AnimeGenreSearch.Gourmet),
        ["awardwinning"] = nameof(AnimeGenreSearch.AwardWinning),
        ["worklife"] = nameof(AnimeGenreSearch.WorkLife),
    };

    private static readonly Dictionary<string, AnimeGenreSearch> GenresByName = BuildNameMap<AnimeGenreSearch>();

        private static readonly Dictionary<string, AnimeStudios> StudiosByName = BuildNameMap<AnimeStudios>();

        private static Dictionary<string, T> BuildNameMap<T>() where T : struct, Enum
        {
            var map = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var value in System.Enum.GetValues(typeof(T)).Cast<T>())
                map[Normalize(value.ToString())] = value;
            return map;
        }

        private static AnimeGenreSearch? ResolveGenre(string name)
        {
            var key = Normalize(name);
            if (GenresByName.TryGetValue(key, out var genre))
                return genre;
            // An alias is an api name, so it points at a member by name rather than being looked up
            // itself: both go through the same map afterwards, which also keeps an alias that has
            // gone stale from resolving to nothing rather than throwing.
            if (GenreAliases.TryGetValue(key, out var member) &&
                GenresByName.TryGetValue(Normalize(member), out var aliased))
                return aliased;
            return null;
        }

        private static AnimeStudios? ResolveStudio(string name)
            => StudiosByName.TryGetValue(Normalize(name), out var studio) ? studio : (AnimeStudios?)null;

        private void FillLinkChips(AnimeGeneralDetailsData data)
        {
            if (data.ExternalLinks == null)
            {
                LinkChips.ReplaceRange(Array.Empty<AnimeExternalLink>());
                return;
            }
            // Four is the number that still reads as a row of chips rather than a wall.
            var items = data.ExternalLinks
                .Where(l => l != null && !string.IsNullOrWhiteSpace(l.Url))
                .Take(5)
                .ToList();
            LinkChips.ReplaceRange(items);
        }

        private void FillAltTitles(AnimeGeneralDetailsData data)
        {
            var items = new List<Tuple<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(data.Title))
                seen.Add(data.Title.Trim());

            if (!string.IsNullOrWhiteSpace(data.TitleJapanese))
            {
                var jp = data.TitleJapanese.Trim();
                if (seen.Add(jp))
                    items.Add(new Tuple<string, string>("Japanese", jp));
            }
            if (!string.IsNullOrWhiteSpace(data.TitleEnglish))
            {
                var en = data.TitleEnglish.Trim();
                if (seen.Add(en))
                    items.Add(new Tuple<string, string>("English", en));
            }
            foreach (var synonym in data.Synonyms ?? new List<string>())
            {
                var cleaned = Regex.Replace(synonym, @" ?\(.*?\)", string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length <= 2 || !seen.Add(cleaned))
                    continue;
                items.Add(new Tuple<string, string>("Also", cleaned));
            }
            AltTitleRows.ReplaceRange(items);
        }
    }
}
