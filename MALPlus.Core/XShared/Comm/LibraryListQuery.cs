using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.ApiResponses;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm
{
    public class LibraryListQuery : Query
    {
        private static readonly HttpClient _anonymousLoadClient = CreateAnonymousLoadClient();

        private static HttpClient CreateAnonymousLoadClient()
        {
            var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = true,
                UseCookies = false
            })
            {
                Timeout = TimeSpan.FromMinutes(1)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Query.DesktopUserAgent);
            return client;
        }

        private readonly AnimeListWorkModes _mode;
        private string _source;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<List<ILibraryData>>> _inFlight = new();

        public LibraryListQuery(string source, AnimeListWorkModes mode)
        {
            Debug.WriteLine($"Getting library for {mode}@{source}.");
            _mode = mode;
            _source = source;
        }

        /// <summary>
        ///     Reads the cached library from disk immediately without ever hitting the network.
        ///     Returns <c>IsStale = true</c> when missing or older than <see cref="Settings.CachePersitence" />.
        /// </summary>
        public static Task<(List<ILibraryData> Items, bool IsStale)> LoadStaleFirstAsync(
            string source, AnimeListWorkModes mode)
            => DataCache.RetrieveLibraryWithStalenessAsync(source, mode);

        public async Task<List<ILibraryData>> GetLibrary(bool force = false, bool forceOtherUser = false,
            bool silentOnFailure = false)
        {
            // The library request asks MAL for up to 1000 entries at once, so it is the
            // single most expensive call at startup. The splash preloads the start tab
            // and the list page asks for the same list moments later; without this both
            // would run and the second would wait for nothing. Sharing the in-flight
            // task means one request that starts while the splash is still up.
            var key = $"{_source}|{_mode}|{force}|{forceOtherUser}";

            while (true)
            {
                var existing = _inFlight.TryGetValue(key, out var running) ? running : null;
                if (existing != null)
                    return new List<ILibraryData>(await existing);

                var mine = GetLibraryCore(force, forceOtherUser, silentOnFailure);
                if (!_inFlight.TryAdd(key, mine))
                {
                    // Another caller won the race; drop ours and use theirs.
                    _ = mine.ContinueWith(t => { var ignored = t.Exception; },
                        TaskContinuationOptions.OnlyOnFaulted);
                    continue;
                }

                try
                {
                    return new List<ILibraryData>(await mine);
                }
                finally
                {
                    _inFlight.TryRemove(key, out _);
                }
            }
        }

        private async Task<List<ILibraryData>> GetLibraryCore(bool force, bool forceOtherUser, bool silentOnFailure)
        {
            var output = force
                ? new List<ILibraryData>()
                : await DataCache.RetrieveDataForUser(_source, _mode) ?? new List<ILibraryData>();
            if (output.Count > 0)
                return output;

            var fetchedCleanly = false;
            try
            {
                var client = await ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync();

                if (forceOtherUser)
                    ResourceLocator.LocalDiagnostics.LogEvent("Falling back to forceOtherUser");

                var offset = 0;
                var i = 0;
                var loop = true; //loop_noop
                var retryCount = 0;
                Exception lastError = null;

                string rawAnime = null;


                Debug.WriteLine($"Loading with offset {offset}");
                if (!forceOtherUser/* && _source.ToLower() == Credentials.UserName.ToLower()*/)
                {
                    try
                    {
                        while (loop)
                        {
                            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                            switch (CurrentApiType)
                            {
                                case ApiType.Mal:
                                    switch (_mode)
                                    {

                                        case AnimeListWorkModes.Anime:
                                            var userTargetAnime = string.IsNullOrWhiteSpace(_source) || string.Equals(_source, Credentials.UserName, StringComparison.OrdinalIgnoreCase)
                                                ? "@me"
                                                : _source;
                                            int animeStatusCode;
                                            bool animeIsSuccess;
                                            using (var animeResponse = await client.GetAsync(
                                                $"https://api.myanimelist.net/v2/users/{userTargetAnime}/animelist?fields=" +
                                                $"title," +
                                                $"alternative_titles," +
                                                $"start_date," +
                                                $"start_season," +
                                                $"status," +
                                                $"media_type," +
                                                $"num_episodes," +
                                                $"mean," +
                                                $"genres," +
                                                $"studios," +
                                                $"average_episode_duration," +
                                                $"source," +
                                                $"list_status{{start_date," +
                                                $"tags," +
                                                $"finish_date," +
                                                $"comments," +
                                                $"priority," +
                                                $"num_episodes_rewatched," +
                                                $"num_times_rewatched," +
                                                $"updated_at}}&limit=1000&offset={offset}&nsfw={ContentFilter.NsfwFlag}", cts.Token))
                                            {
                                                animeStatusCode = (int)animeResponse.StatusCode;
                                                animeIsSuccess = animeResponse.IsSuccessStatusCode;
                                                rawAnime = await animeResponse.Content.ReadAsStringAsync();
                                            }

                                            if (string.IsNullOrEmpty(rawAnime))
                                                return await DataCache.RetrieveDataForUser(_source, _mode, ignoreExpiration: true) ?? output;

                                            Root anime;
                                            try
                                            {
                                                if (!animeIsSuccess || rawAnime.TrimStart().StartsWith("<"))
                                                    throw new HttpRequestException($"MAL returned non-JSON response ({animeStatusCode})");

                                                anime = JsonSerializer.Deserialize<Root>(rawAnime, AppJson.Options);
                                            }
                                            catch (Exception)
                                            {
                                                ResourceLocator.LocalDiagnostics.LogEvent($"AnimeList parse failed (status={animeStatusCode}, len={rawAnime?.Length ?? 0})");
                                                var cached = await DataCache.RetrieveDataForUser(_source, _mode, ignoreExpiration: true);
                                                if (cached != null && cached.Count > 0)
                                                    return cached;
                                                return await GetLibrary(force, true, silentOnFailure);
                                            }

                                            retryCount = 0;
                                            offset += anime.data?.Count ?? 0;

                                            if (anime.paging?.next == null)
                                            {
                                                loop = false;
                                                fetchedCleanly = true;
                                            }


                                            foreach (var node in anime.data)
                                            {
                                                var item = node.node;
                                                var title = item.title;
                                                string alternateTitle = null;

                                                if (!string.IsNullOrWhiteSpace(item.alternative_titles?.en))
                                                {
                                                    ResourceLocator.EnglishTitlesProvider.AddOrUpdate(item.id, true, item.alternative_titles.en);
                                                    alternateTitle = item.alternative_titles.en;
                                                }
                                                else if (ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(item.id, true, out var engTitle))
                                                {
                                                    alternateTitle = engTitle;
                                                }

                                                if (Settings.PreferEnglishTitles && !string.IsNullOrWhiteSpace(alternateTitle))
                                                {
                                                    title = alternateTitle;
                                                    alternateTitle = item.title;
                                                }

                                                try
                                                {
                                                    var airStartDate = item.start_date;
                                                    if (string.IsNullOrEmpty(airStartDate) && item.start_season != null && item.start_season.year > 0)
                                                    {
                                                        var m = item.start_season.season?.ToLower() switch
                                                        {
                                                            "winter" => "01",
                                                            "spring" => "04",
                                                            "summer" => "07",
                                                            "fall" => "10",
                                                            _ => "01"
                                                        };
                                                        airStartDate = $"{item.start_season.year}-{m}-01";
                                                    }

                                                    output.Add(new AnimeLibraryItemData
                                                    {
                                                        Title = title,
                                                        ImgUrl =
                                                            item?.main_picture?.large ?? item?.main_picture?.medium,
                                                        Type = (int) GetMediaType(),
                                                        MalId = item.id,
                                                        MyStatus = ParseAnimeStatus(node.list_status.status),
                                                        MyEpisodes = node.list_status.num_episodes_watched,
                                                        AllEpisodes = item.num_episodes,
                                                        MyStartDate = FixDate(node.list_status.start_date),
                                                        MyEndDate = FixDate(node.list_status.finish_date),
                                                        MyScore = node.list_status.score,
                                                        GlobalScore = item.mean,
                                                        Notes = string.Join(",", node.list_status.tags),
                                                        Comment = node.list_status.comments,
                                                        IsRewatching = node.list_status.is_rewatching,
                                                        LastWatched = node.list_status.updated_at,
                                                        AlternateTitle = alternateTitle,
                                                        Priority = (AnimePriority)node.list_status?.priority,
                                                        AirStartDate = airStartDate,
                                                        RewatchingCount = node.list_status.num_times_rewatched,
                                                        Genres = item.genres?.Where(g => !string.IsNullOrWhiteSpace(g?.name)).Select(g => g.name).ToList() ?? new List<string>(),
                                                        Studios = item.studios?.Where(s => !string.IsNullOrWhiteSpace(s?.name)).Select(s => s.name).ToList() ?? new List<string>(),
                                                        AverageEpisodeDurationSeconds = item.average_episode_duration,
                                                        Source = item.source,
                                                    });

                                                    if (!string.IsNullOrEmpty(airStartDate))
                                                    {
                                                        DataCache.RegisterVolatileData(item.id, new VolatileDataCache
                                                        {
                                                            GlobalScore = item.mean,
                                                            AirStartDate = airStartDate
                                                        });
                                                    }
                                                }
                                                catch (Exception e)
                                                {
                                                    ResourceLocator.LocalDiagnostics.TrackException(e,
                                                        "Load anime entry");
                                                }

                                                i++;

                                                AnimeType GetMediaType()
                                                {
                                                    return MalTypeParser.ParseAnimeType(item.media_type);
                                                }
                                            }


                                            break;
                                        case AnimeListWorkModes.Manga:
                                            var userTargetManga = string.IsNullOrWhiteSpace(_source) || string.Equals(_source, Credentials.UserName, StringComparison.OrdinalIgnoreCase)
                                                ? "@me"
                                                : _source;
                                            string rawManga;
                                            int mangaStatusCode;
                                            bool mangaIsSuccess;
                                            using (var mangaResponse = await client.GetAsync(
                                                $"https://api.myanimelist.net/v2/users/{userTargetManga}/mangalist?fields=" +
                                                $"title," +
                                                $"alternative_titles," +
                                                $"start_date," +
                                                $"status," +
                                                $"media_type," +
                                                $"num_chapters," +
                                                $"num_volumes," +
                                                $"mean," +
                                                $"genres," +
                                                $"list_status{{start_date," +
                                                $"tags," +
                                                $"finish_date," +
                                                $"comments," +
                                                $"priority," +
                                                $"num_times_reread," +
                                                $"updated_at}}&limit=1000&offset={offset}&nsfw={ContentFilter.NsfwFlag}", cts.Token))
                                            {
                                                mangaStatusCode = (int)mangaResponse.StatusCode;
                                                mangaIsSuccess = mangaResponse.IsSuccessStatusCode;
                                                rawManga = await mangaResponse.Content.ReadAsStringAsync();
                                            }

                                            if (string.IsNullOrEmpty(rawManga))
                                                return await DataCache.RetrieveDataForUser(_source, _mode, ignoreExpiration: true) ?? output;

                                            Root manga;
                                            try
                                            {
                                                if (!mangaIsSuccess || rawManga.TrimStart().StartsWith("<"))
                                                    throw new HttpRequestException($"MAL returned non-JSON response ({mangaStatusCode})");

                                                manga = JsonSerializer.Deserialize<Root>(rawManga, AppJson.Options);
                                            }
                                            catch (Exception)
                                            {
                                                ResourceLocator.LocalDiagnostics.LogEvent($"MangaList parse failed (status={mangaStatusCode}, len={rawManga?.Length ?? 0})");
                                                var cached = await DataCache.RetrieveDataForUser(_source, _mode, ignoreExpiration: true);
                                                if (cached != null && cached.Count > 0)
                                                    return cached;
                                                return await GetLibrary(force, true, silentOnFailure);
                                            }
                                            retryCount = 0;
                                            offset += manga.data?.Count ?? 0;

                                            if (manga.paging?.next == null)
                                            {
                                                loop = false;
                                                fetchedCleanly = true;
                                            }

                                            foreach (var node in manga.data)
                                            {
                                                var item = node.node;
                                                var title = item.title;
                                                string alternateTitle = null;

                                                if (!string.IsNullOrWhiteSpace(item.alternative_titles?.en))
                                                {
                                                    ResourceLocator.EnglishTitlesProvider.AddOrUpdate(item.id, false, item.alternative_titles.en);
                                                    alternateTitle = item.alternative_titles.en;
                                                }
                                                else if (ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(item.id, false, out var engTitle))
                                                {
                                                    alternateTitle = engTitle;
                                                }

                                                if (Settings.PreferEnglishTitles && !string.IsNullOrWhiteSpace(alternateTitle))
                                                {
                                                    title = alternateTitle;
                                                    alternateTitle = item.title;
                                                }

                                                try
                                                {
                                                    output.Add(new MangaLibraryItemData
                                                    {
                                                        Title = title,
                                                        ImgUrl =
                                                            item?.main_picture?.large ?? item?.main_picture?.medium,
                                                        Id = item.id,
                                                        AllEpisodes = item.num_chapters,
                                                        MyEpisodes = node.list_status.num_chapters_read,
                                                        AllVolumes = item.num_volumes,
                                                        MyVolumes = node.list_status.num_volumes_read,
                                                        MalId = item.id,
                                                        Type = (int) GetMangaMediaType(),
                                                        MyScore = node.list_status.score,
                                                        GlobalScore = item.mean,
                                                        Notes = string.Join(",", node.list_status.tags),
                                                        Comment = node.list_status.comments,
                                                        IsRewatching = node.list_status.is_rereading,
                                                        MyStatus = ParseMangaStatus(node.list_status.status),
                                                        MyStartDate = FixDate(node.list_status.start_date),
                                                        MyEndDate = FixDate(node.list_status.finish_date),
                                                        AlternateTitle = alternateTitle,
                                                        LastWatched = node.list_status.updated_at,
                                                        Priority = (AnimePriority)node.list_status.priority,
                                                        AirStartDate = item.start_date,
                                                        RewatchingCount = node.list_status.num_times_reread,
                                                        Genres = item.genres?.Where(g => !string.IsNullOrWhiteSpace(g?.name)).Select(g => g.name).ToList() ?? new List<string>(),
                                                    });
                                                }
                                                catch (Exception e)
                                                {
                                                    ResourceLocator.LocalDiagnostics.TrackException(e,
                                                        "Load manga entry");
                                                }

                                                i++;

                                                MangaType GetMangaMediaType()
                                                {
                                                    return MalTypeParser.ParseMangaType(item.media_type);
                                                }
                                            }

                                            break;
                                        default:
                                            throw new ArgumentOutOfRangeException(nameof(_mode),
                                                "You gave me something different than anime/manga... b..b-baka (GetLibrary)");
                                    }

                                    break;
                                default:
                                    throw new ArgumentOutOfRangeException();
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        ResourceLocator.LocalDiagnostics.TrackExceptionWithAttachment(e, $"len={rawAnime?.Length ?? 0}\n{e}", "GetLibraryApi");
                        return await GetLibrary(false, true, silentOnFailure);
                    }
                }
                else //other user
                {
                    var americanDateTime = true;
                    while (loop)
                    {

                        try
                        {
                            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));

                            switch (_mode)
                            {
                                case AnimeListWorkModes.Anime:
                                    using (var animeReponse = await _anonymousLoadClient.GetAsync(
                                        $"https://myanimelist.net/animelist/{Uri.EscapeDataString(_source ?? string.Empty)}/load.json?offset={offset}&status=7&order=5",
                                        cts.Token))
                                    {
                                        if (!animeReponse.IsSuccessStatusCode)
                                            return await DataCache.RetrieveDataForUser(_source, _mode) ?? output;

                                        rawAnime = await animeReponse.Content.ReadAsStringAsync();
                                    }

                                    if (string.IsNullOrEmpty(rawAnime))
                                        return await DataCache.RetrieveDataForUser(_source, _mode) ?? output;

                                    var anime = JsonSerializer.Deserialize<List<RootObject>>(rawAnime, AppJson.Options);
                                    offset += anime.Count;

                                    if (anime.Count < 300)
                                    {
                                        loop = false;
                                        fetchedCleanly = true;
                                    }
                                    else
                                    {
                                        //MAL likes to throw "too many requests"
                                        await Task.Delay(200);
                                    }

                                    //on first loop
                                    if (output.Count == 0)
                                    {
                                        var dates = anime.Select(o => o.start_date_string)
                                            .Concat(anime.Select(o => o.finish_date_string))
                                            .Where(s => !string.IsNullOrEmpty(s));
                                        foreach (var date in dates)
                                        {
                                            var tokens = date.Split('-');
                                            var first = int.Parse(tokens[0]);
                                            var second = int.Parse(tokens[1]);

                                            if (first > 12) //first is day thus european
                                            {
                                                americanDateTime = false;
                                                break;
                                            }

                                            if (second > 12) //day is on 2nd pos thus american
                                            {
                                                americanDateTime = true;
                                                break;
                                            }
                                        }
                                    }

                                    foreach (var item in anime)
                                    {
                                        var title = "";
                                        string alternateTitle = null;
                                        title = item.anime_title;

                                        if (Settings.PreferEnglishTitles &&
                                            ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(
                                                item.anime_id, true, out var engTitle))
                                        {
                                            alternateTitle = title;
                                            title = engTitle;
                                        }

                                        if (!string.IsNullOrEmpty(item.anime_image_path))
                                        {
                                            item.anime_image_path =
                                                Regex.Replace(item.anime_image_path, @"\/r\/\d+x\d+", "");
                                            var qIdx = item.anime_image_path.IndexOf('?');
                                            if (qIdx >= 0)
                                                item.anime_image_path = item.anime_image_path.Substring(0, qIdx);
                                        }

                                        if (!string.IsNullOrEmpty(item.start_date_string))
                                        {
                                            var startDateTokens = item.start_date_string.Split('-');
                                            var yearToken = int.Parse(startDateTokens[2]);
                                            item.start_date_string =
                                                $"{(yearToken < 50 ? $"20{yearToken.ToString().PadLeft(2, '0')}" : $"19{yearToken.ToString().PadLeft(2, '0')}")}" +
                                                $"-{startDateTokens[americanDateTime ? 0 : 1]}" +
                                                $"-{startDateTokens[americanDateTime ? 1 : 0]}";
                                        }

                                        if (!string.IsNullOrEmpty(item.finish_date_string))
                                        {
                                            var endDateTokens = item.finish_date_string.Split('-');
                                            var yearToken = int.Parse(endDateTokens[2]);
                                            item.finish_date_string =
                                                $"{(yearToken < 50 ? $"20{yearToken.ToString().PadLeft(2, '0')}" : $"19{yearToken.ToString().PadLeft(2, '0')}")}" +
                                                $"-{endDateTokens[americanDateTime ? 0 : 1]}" +
                                                $"-{endDateTokens[americanDateTime ? 1 : 0]}";
                                        }

                                        output.Add(new AnimeLibraryItemData
                                        {
                                            Title = title,
                                            ImgUrl = item.anime_image_path,
                                            Type = (int) GetMediaType(),
                                            MalId = item.anime_id,
                                            MyStatus = (AnimeStatus) item.status,
                                            MyEpisodes = item.num_watched_episodes,
                                            AllEpisodes = item.anime_num_episodes,
                                            MyStartDate = item.start_date_string,
                                            MyEndDate = item.finish_date_string,
                                            MyScore = item.score,
                                            Notes = item.tags,
                                            IsRewatching = item.is_rewatching > 0,
                                            LastWatched = DateTime.Today.Subtract(TimeSpan.FromMinutes(i)),
                                            AlternateTitle = alternateTitle,
                                            Priority = PriorityStringToPriority(item.priority_string),
                                        });
                                        i++;

                                        AnimeType GetMediaType()
                                        {
                                            return MalTypeParser.ParseAnimeType(item.anime_media_type_string);
                                        }
                                    }

                                    break;
                                case AnimeListWorkModes.Manga:
                                    string rawManga;
                                    using (var reponseManga = await _anonymousLoadClient.GetAsync(
                                        $"https://myanimelist.net/mangalist/{Uri.EscapeDataString(_source ?? string.Empty)}/load.json?offset={offset}&status=7&order=5",
                                        cts.Token))
                                    {
                                        if (!reponseManga.IsSuccessStatusCode)
                                            return await DataCache.RetrieveDataForUser(_source, _mode) ?? output;

                                        rawManga = await reponseManga.Content.ReadAsStringAsync();
                                    }

                                    if (string.IsNullOrEmpty(rawManga))
                                        return await DataCache.RetrieveDataForUser(_source, _mode) ?? output;


                                    var manga = JsonSerializer.Deserialize<List<MangaRootObject>>(rawManga, AppJson.Options);

                                    offset += manga.Count;

                                    if (manga.Count < 300)
                                    {
                                        loop = false;
                                        fetchedCleanly = true;
                                    }

                                    //on first loop
                                    if (output.Count == 0)
                                    {
                                        var dates = manga.Select(o => o.start_date_string)
                                            .Concat(manga.Select(o => o.finish_date_string))
                                            .Where(s => !string.IsNullOrEmpty(s));
                                        foreach (var date in dates)
                                        {
                                            var tokens = date.Split('-');
                                            var first = int.Parse(tokens[0]);
                                            var second = int.Parse(tokens[1]);

                                            if (first > 12) //first is day thus european
                                            {
                                                americanDateTime = false;
                                                break;
                                            }

                                            if (second > 12) //day is on 2nd pos thus american
                                            {
                                                americanDateTime = true;
                                                break;
                                            }
                                        }
                                    }

                                    foreach (var item in manga)
                                    {
                                        var title = "";
                                        string alternateTitle = null;
                                        title = item.manga_title;

                                        if (Settings.PreferEnglishTitles &&
                                            ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(
                                                item.manga_id, false, out var engTitle))
                                        {
                                            alternateTitle = title;
                                            title = engTitle;
                                        }


                                        if (!string.IsNullOrEmpty(item.manga_image_path))
                                        {
                                            item.manga_image_path =
                                                Regex.Replace(item.manga_image_path, @"\/r\/\d+x\d+", "");
                                            var qIdx = item.manga_image_path.IndexOf('?');
                                            if (qIdx >= 0)
                                                item.manga_image_path = item.manga_image_path.Substring(0, qIdx);
                                        }

                                        if (!string.IsNullOrEmpty(item.start_date_string))
                                        {
                                            var startDateTokens = item.start_date_string.Split('-');
                                            var yearToken = int.Parse(startDateTokens[2]);
                                            item.start_date_string =
                                                $"{(yearToken < 50 ? $"20{yearToken.ToString().PadLeft(2, '0')}" : $"19{yearToken.ToString().PadLeft(2, '0')}")}-{startDateTokens[americanDateTime ? 0 : 1]}-{startDateTokens[americanDateTime ? 1 : 0]}";
                                        }

                                        if (!string.IsNullOrEmpty(item.finish_date_string))
                                        {
                                            var endDateTokens = item.finish_date_string.Split('-');
                                            var yearToken = int.Parse(endDateTokens[2]);
                                            item.finish_date_string =
                                                $"{(yearToken < 50 ? $"20{yearToken.ToString().PadLeft(2, '0')}" : $"19{yearToken.ToString().PadLeft(2, '0')}")}-{endDateTokens[americanDateTime ? 0 : 1]}-{endDateTokens[americanDateTime ? 1 : 0]}";
                                        }

                                        output.Add(new MangaLibraryItemData
                                        {
                                            Title = title,
                                            ImgUrl = item.manga_image_path,
                                            Id = item.manga_id,
                                            AllEpisodes = item.manga_num_chapters,
                                            MyEpisodes = item.num_read_chapters,
                                            AllVolumes = item.manga_num_volumes,
                                            MyVolumes = item.num_read_volumes,
                                            MalId = item.manga_id,
                                            Type = (int) GetMangaMediaType(),
                                            MyScore = item.score,
                                            Notes = item.tags,
                                            IsRewatching = item.is_rereading > 0,
                                            MyStatus = (AnimeStatus) item.status,
                                            MyStartDate = item.start_date_string,
                                            MyEndDate = item.finish_date_string,
                                            AlternateTitle = alternateTitle,
                                            LastWatched = DateTime.Today.Subtract(TimeSpan.FromMinutes(i)),
                                            Priority = PriorityStringToPriority(item.priority_string)
                                        });
                                        i++;

                                        MangaType GetMangaMediaType()
                                        {
                                            return MalTypeParser.ParseMangaType(item.manga_media_type_string);
                                        }
                                    }

                                    break;
                                default:
                                    throw new ArgumentOutOfRangeException(nameof(_mode),
                                        "You gave me something different than anime/manga... b..b-baka (GetLibrary)");
                            }
                        }
                        catch (Exception e)
                        {
                            ResourceLocator.LocalDiagnostics.TrackException(e);
                            lastError = e;
                            CoreLog.Warn("LibraryList", "MALPLUS library read failed: " + e);
                            var authFailure = LooksLikeAuthFailure(e);
                            if (authFailure || retryCount >= 2)
                            {
                                loop = false;

                                //"sign in again" was shown for EVERY failure here, including plain
                                //timeouts and rate limits, which made a healthy session look dead.
                                //Only an actual auth rejection earns that message.
                                var cachedFallback = await DataCache.RetrieveDataForUser(_source, _mode, ignoreExpiration: true);
                                if (cachedFallback != null && cachedFallback.Count > 0)
                                    return cachedFallback;

                                if (!silentOnFailure || authFailure)
                                {
                                    ResourceLocator.DispatcherAdapter.Run(() =>
                                        ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                                            authFailure
                                                ? "Failed to authorize with MyAnimeList, please try signing in again."
                                                : "Could not load your list from MyAnimeList. The session is still signed in, this looks like a network or server hiccup.",
                                            "Error"));
                                }
                            }
                            else
                            {
                                retryCount++;
                                // Evict potentially stale pooled sockets left over from device sleep/Doze
                                ResourceLocator.MalHttpContextProvider.InvalidateApiContext();
                                var delayMs = retryCount == 1 ? 1000 : 2000;
                                CoreLog.Info("LibraryList", $"library read retry {retryCount}/2 after {delayMs}ms");
                                await Task.Delay(TimeSpan.FromMilliseconds(delayMs));
                                client = await ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync();
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                ResourceLocator.LocalDiagnostics.TrackException(e);
            }

            if (fetchedCleanly)
                _ = DataCache.SaveDataForUser(_source, output, _mode);
            return output;
        }

        /// <summary>
        ///     Tells a genuine credential rejection apart from a transient failure. Hummingbird
        ///     answers 401/403 for a dead token but also throws plain timeouts, 429s and
        ///     deserialisation errors, and telling the user to sign in again for those makes a
        ///     perfectly valid session look broken.
        /// </summary>
        private static bool LooksLikeAuthFailure(Exception error)
            => MALPlus.XShared.Utils.AuthFailure.LooksLikeAuthFailure(error);

        private string FixDate(string date)
        {
            if (string.IsNullOrWhiteSpace(date))
                return null;

            if (date.Length == 10)
                return date;

            if (date.Length == 4) //only year
                return $"{date}-00-00";

            if (date.Length == 7) //year + month
                return $"{date}-00";

            return date;
        }

        private AnimeStatus ParseAnimeStatus(string status)
        {
            return status switch
            {
                "watching" => AnimeStatus.Watching,
                "completed" => AnimeStatus.Completed,
                "on_hold" => AnimeStatus.OnHold,
                "dropped" => AnimeStatus.Dropped,
                "plan_to_watch" => AnimeStatus.PlanToWatch,
                _ => AnimeStatus.PlanToWatch
            };
        }

        private AnimeStatus ParseMangaStatus(string status)
        {
            return status switch
            {
                "reading" => AnimeStatus.Watching,
                "completed" => AnimeStatus.Completed,
                "on_hold" => AnimeStatus.OnHold,
                "dropped" => AnimeStatus.Dropped,
                "plan_to_read" => AnimeStatus.PlanToWatch,
                _ => AnimeStatus.PlanToWatch
            };
        }

        private AnimePriority PriorityStringToPriority(string itemPriorityString)
        {
            switch (itemPriorityString)
            {
                case "Low":
                    return AnimePriority.Low;
                case "Medium":
                    return AnimePriority.Medium;
                case "High":
                    return AnimePriority.High;
            }

            return AnimePriority.Low;
        }


        public class MainPicture
        {
            public string medium { get; set; }
            public string large { get; set; }
        }

        public class MyListStatus
        {
            public string status { get; set; }
            public int score { get; set; }
            public int num_episodes_watched { get; set; }
            public bool is_rewatching { get; set; }
            public DateTime updated_at { get; set; }
            public string start_date { get; set; }
            public List<string> tags { get; set; }
            public string comments { get; set; }
            public int priority { get; set; }
            public string finish_date { get; set; }
            public bool is_rereading { get; set; }
            public int num_volumes_read { get; set; }
            public int num_chapters_read { get; set; }
            public int num_times_rewatched { get; set; }
            public int num_times_reread { get; set; }

        }

        public class AlternativeTitles
        {
            public List<string> synonyms { get; set; }
            public string en { get; set; }
            public string ja { get; set; }
        }

        public class StartSeason
        {
            public int year { get; set; }
            public string season { get; set; }
        }

        public class NamedEntity
        {
            public int id { get; set; }
            public string name { get; set; }
        }

        public class Node
        {
            public int id { get; set; }
            public AlternativeTitles alternative_titles { get; set; }
            public string title { get; set; }
            public MainPicture main_picture { get; set; }
            public string status { get; set; }
            public string media_type { get; set; }
            public int num_episodes { get; set; }
            public int num_chapters { get; set; }
            public int num_volumes { get; set; }
            public string start_date { get; set; }
            public StartSeason start_season { get; set; }
            public List<NamedEntity> genres { get; set; }
            public List<NamedEntity> studios { get; set; }
            public int average_episode_duration { get; set; }
            public string source { get; set; }

            /// <summary>
            ///     Community mean, requested through fields=. Without it the payload carries no score at
            ///     all and the card can only show one once the entry has been opened, which is why the
            ///     library used to fill in piecemeal as you visited entries.
            /// </summary>
            public float mean { get; set; }

        }

        public class Datum
        {
            public Node node { get; set; }
            public MyListStatus list_status { get; set; }
        }

        public class Paging
        {
            public string next { get; set; }
        }

        public class Root
        {
            public List<Datum> data { get; set; }
            public Paging paging { get; set; }
        }


        public class RootObject
        {
            public int status { get; set; }
            public int score { get; set; }
            public string tags { get; set; }
            public int? is_rewatching { get; set; }
            public int num_watched_episodes { get; set; }
            public string anime_title { get; set; }
            public int anime_num_episodes { get; set; }
            public int anime_id { get; set; }
            public string anime_image_path { get; set; }
            public string anime_media_type_string { get; set; }
            public string start_date_string { get; set; }
            public string finish_date_string { get; set; }
            public string priority_string { get; set; }
        }


        public class MangaRootObject
        {
            public int status { get; set; }
            public int score { get; set; }
            public string tags { get; set; }
            public int? is_rereading { get; set; }
            public int num_read_chapters { get; set; }
            public int num_read_volumes { get; set; }
            public string manga_title { get; set; }
            public int manga_num_chapters { get; set; }
            public int manga_num_volumes { get; set; }
            public int manga_id { get; set; }
            public string manga_image_path { get; set; }
            public string manga_media_type_string { get; set; }
            public string start_date_string { get; set; }
            public string finish_date_string { get; set; }
            public string priority_string { get; set; }
        }
    }
}