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
        private async Task<bool> LoadDetailsCoreAsync(bool force)
        {
            var leftGenres = new List<string>();
            var rightGenres = new List<string>();
            var information = new List<Tuple<string, string>>();
            var stats = new List<Tuple<string, string>>();
            var openings = new List<string>();
            var endings = new List<string>();
            var studiosBackfill = "";
            var seasonBackfill = "";
            var rankBackfill = "";
            var popularityBackfill = "";
            var membersBackfill = "";
            var favoritesBackfill = "";
            var hasBroadcast = false;
            ExactAiringTimeData airingTime = null;
            var requestId = Id;
            var requestMalId = MalId;
            var requestAnimeMode = AnimeMode;
// Manga statuses come through as "Finished Publishing" (was a bare "Finished" before MapStatus
// learned the manga vocabulary), so an equality test against "Finished" never matched and every
// finished manga was treated as still airing: 1-day TTL re-fetches and no permanent cache entry.
var isAiring = !IsFinishedStatus(Status);
            var data = await new AnimeDetailsMalQuery(requestMalId, requestAnimeMode).GetDetails(force, isAiring);
            if (data == null || requestId != Id || requestMalId != MalId || requestAnimeMode != AnimeMode)
                return false;

            try
            {
                var i = 1;
                foreach (var genre in data.Information.FirstOrDefault(s => s.StartsWith("Genres:"))?.Substring(7).Split(',') ?? Enumerable.Empty<string>())
                {
                    if (i % 2 == 0)
                        leftGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    else
                        rightGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    i++;
                }
            }
            catch
            {

            }

            try
            {
                if (Id == 5680 || Id == 7791 || Id == 9617)
                {
                    var musicIndex = leftGenres.FindIndex(genre => genre.Trim() == "Music");
                    if (musicIndex >= 0)
                        leftGenres[musicIndex] = "Certainly NOT Music Anime...";
                    else
                    {
                        musicIndex = rightGenres.FindIndex(genre => genre.Trim() == "Music");
                        if (musicIndex >= 0)
                            rightGenres[musicIndex] = "Certainly NOT Music Anime...";
                    }
                }
            }
            catch
            {

            }

            foreach (var info in data.Information)
            {
                try
                {
                    var infoString = info;
                    if (info.StartsWith("Genres:"))
                        continue;
                    infoString = infoString.Replace(", add some", "");
                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Broadcast" && value != "Unknown")
                    {
                        hasBroadcast = true;
                        airingTime = data.ExtractAiringTime();
                    }

// Only what the hero genuinely already prints is dropped. Aired and Premiered used to be
                    // filtered out here too, on the grounds that the hero has the year; but the hero
                    // says neither the season nor when the run ended, so the merged tab needs both
                    // and they were arriving as nothing.
                    var duplicated = label == "Type" || label == "Episodes" || label == "Status" || label == "Studios";
                    if (label == "Studios" && string.IsNullOrEmpty(GeneralStudios))
                        studiosBackfill = value;
                    if (label == "Premiered" && string.IsNullOrEmpty(GeneralSeason))
                        seasonBackfill = value;
                    if (!duplicated)
                        information.Add(new Tuple<string, string>(label, value));
                }
                catch (Exception)
                {

                }

            }
            if(_synonyms?.Any() ?? false)
                information.Add(new Tuple<string, string>("Alt. Titles", string.Join("\n", _synonyms)));

            foreach (var statistic in data.Statistics)
            {
                try
                {
                    var scoredByMatch = Regex.Match(statistic, @"\(scored by\s+([^)]+)\)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var infoString = statistic;
                    var pos = infoString.IndexOf("1 indicates", StringComparison.Ordinal);
                    if (pos != -1)
                        continue;
                    pos = infoString.IndexOf("2 based", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();
                    pos = infoString.IndexOf("(scored", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();

                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Rank" && string.IsNullOrEmpty(GeneralRank))
                        rankBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Popularity" && string.IsNullOrEmpty(GeneralPopularity))
                        popularityBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Members" && string.IsNullOrEmpty(GeneralMembers))
                        membersBackfill = value;
                    if (label == "Favorites" && string.IsNullOrEmpty(GeneralFavorites))
                        favoritesBackfill = value;
                    if (label == "Score")
                    {
                        if (scoredByMatch.Success && !string.IsNullOrWhiteSpace(scoredByMatch.Groups[1].Value))
                            stats.Add(new Tuple<string, string>("Scored by", scoredByMatch.Groups[1].Value.Trim()));
                        continue;
                    }
                    if (label == "Rank" || label == "Popularity" || label == "Members" || label == "Favorites")
                        continue;
                    if (!string.IsNullOrWhiteSpace(value))
                        stats.Add(new Tuple<string, string>(label, value));
                }
                catch
                {

                }

            }

            openings.AddRange(data.Openings.Where(op => !string.IsNullOrWhiteSpace(op)));
            endings.AddRange(data.Endings.Where(ed => !string.IsNullOrWhiteSpace(ed)));

            if (hasBroadcast && _animeItemReference is AnimeItemViewModel vm)
            {
                if (airingTime != null)
                {
                    if (!DataCache.TryRetrieveDataForId(Id, out _))
                        DataCache.RegisterVolatileData(Id, new VolatileDataCache());
                    DataCache.UpdateVolatileDataWithExactDate(Id, airingTime);
                    vm.ParentAbstraction.ExactAiringTime = airingTime;
                }
                else
                    DataCache.RegisterVolatileDataAiringTimeFetchFailure(Id);
            }

            LeftGenres.Clear();
            foreach (var genre in leftGenres)
                LeftGenres.Add(genre);
            RightGenres.Clear();
            foreach (var genre in rightGenres)
                RightGenres.Add(genre);
            Information.Clear();
            foreach (var item in information)
                Information.Add(item);
            Stats.Clear();
            foreach (var item in stats)
                Stats.Add(item);
            OPs.Clear();
            foreach (var opening in openings)
                OPs.Add(opening);
            EDs.Clear();
            foreach (var ending in endings)
                EDs.Add(ending);
            RaisePropertyChanged(() => OpEdVisible);
            RaisePropertyChanged(() => OpsVisible);
            RaisePropertyChanged(() => EdsVisible);
RaisePropertyChanged(() => OpEdEmptyVisible);
                // These three are answered off GeneralStudios and the two new production strings, and
                // all three can still be filled by the scrape backfills that run AFTER the block which
                // first announced them. Asking again here is what stops PRODUCTION from rendering as
                // an empty box under a heading.
RaisePropertyChanged(() => ProducersVisible);
              // The trailer button binds IsVisible to HasTrailer, so that is the name the view has
              // to hear. Announcing TrailerUrl does nothing for it: a computed bool only re-reads
              // when its own name comes through, which is the same trap already fixed for the
              // section flags just above. Without this the button only ever appears on the second
              // entry opened in a session, because by then the singleton already held a trailer
              // from the first one and the binding evaluated true when the page attached.
              RaisePropertyChanged(() => HasTrailer);
                    RaisePropertyChanged(() => MalStatsVisible);
                OpEdThemes = new List<AnimeThemesHelper.ThemeVideo>();

            if (string.IsNullOrEmpty(GeneralStudios) && !string.IsNullOrEmpty(studiosBackfill))
                GeneralStudios = studiosBackfill;
            if (string.IsNullOrEmpty(GeneralSeason) && !string.IsNullOrEmpty(seasonBackfill))
                GeneralSeason = seasonBackfill;
            if (string.IsNullOrEmpty(GeneralRank) && !string.IsNullOrEmpty(rankBackfill))
                GeneralRank = rankBackfill;
            if (string.IsNullOrEmpty(GeneralPopularity) && !string.IsNullOrEmpty(popularityBackfill))
                GeneralPopularity = popularityBackfill;
            if (string.IsNullOrEmpty(GeneralMembers) && !string.IsNullOrEmpty(membersBackfill))
                GeneralMembers = membersBackfill;
            if (string.IsNullOrEmpty(GeneralFavorites) && !string.IsNullOrEmpty(favoritesBackfill))
                GeneralFavorites = favoritesBackfill;

            // The scrape can only offer these as text, so the numeric fields the compact rows need
            // are recovered from the backfill when the structured payload had nothing.
            if (_rankNumber <= 0) _rankNumber = ParseLeadingNumber(rankBackfill);
            if (_popularityNumber <= 0) _popularityNumber = ParseLeadingNumber(popularityBackfill);
            if (_membersNumber <= 0) _membersNumber = ParseLeadingNumber(membersBackfill);
            if (_favoritesNumber <= 0) _favoritesNumber = ParseLeadingNumber(favoritesBackfill);

            BuildDetailsRows(information, stats, GeneralSeason);

            _loadedDetails = true;
            DetailedDataVisibility = true;
            DetailsAvailable = true;
            RaisePropertyChanged(() => GeneralStudios);
            RaisePropertyChanged(() => GeneralSeason);
            RaisePropertyChanged(() => GeneralRank);
            RaisePropertyChanged(() => GeneralPopularity);
            RaisePropertyChanged(() => GeneralMembers);
            RaisePropertyChanged(() => GeneralFavorites);
            RaisePropertyChanged(() => AnimeMode);
            OnDetailsLoaded?.Invoke();

            if ((openings.Count > 0 || endings.Count > 0) && !string.IsNullOrEmpty(Title))
            {
                var atId = Id;
                var atAnime = AnimeMode;
                _ = Task.Run(async () =>
                {
                    // By MAL id, not by name. A name is what the two sources disagree about: AnimeThemes
                    // calls Psyren "PSYЯEN", with a Cyrillic letter, so a search by the name this app
                    // uses finds nothing at all and the tab had no video for it. The id is the same
                    // number on both sides.
                    var themes = await AnimeThemesHelper.GetThemesAsync(atId);
                    System.Diagnostics.Debug.WriteLine(
                        $"MALPlus Themes preload id={atId} themes={themes?.Count ?? 0}");
                    // Keep the result: tapping an OP/ED needs it to match against, and the
                    // in-memory AnimeThemes cache dies with the process.
                    OpEdThemes = themes;
                });
            }
            return true;
        }
    }
}
