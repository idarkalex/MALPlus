using System.Windows.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.Services;

public static class MauiDetailsNavigationHandoff
{
    private static readonly object Sync = new();
    private static readonly Dictionary<(int Id, bool AnimeMode), AnimeDetailsPageNavigationArgs> Pending = new();
    private static bool _navigating;
    private static long _lastNavTick;

    public static void Set(AnimeDetailsPageNavigationArgs args)
    {
        if (args == null)
            return;
        lock (Sync)
            Pending[(args.Id, args.AnimeMode)] = args;
    }

    public static AnimeDetailsPageNavigationArgs Take(int id, bool animeMode)
    {
        lock (Sync)
        {
            if (!Pending.TryGetValue((id, animeMode), out var args))
                return null;
            Pending.Remove((id, animeMode));
            return args;
        }
    }

    /// <summary>
    ///     Guards details route pushes against double-clicks and overlapping WinUI Frame transitions.
    ///     Returns true if navigation ran, false if ignored by the debounce guard.
    /// </summary>
    public static async Task<bool> NavigateAsync(string route, AnimeDetailsPageNavigationArgs handoffArgs = null)
    {
        if (string.IsNullOrWhiteSpace(route))
            return false;

        lock (Sync)
        {
            var now = Environment.TickCount64;
            if (_navigating || now - _lastNavTick < 600)
                return false;
            _navigating = true;
            _lastNavTick = now;
            if (handoffArgs != null)
                Pending[(handoffArgs.Id, handoffArgs.AnimeMode)] = handoffArgs;
        }

        if (handoffArgs != null)
        {
            var prewarmImg = (handoffArgs.AnimeItem as AnimeItemViewModel)?.ImgUrl ?? handoffArgs.PreviewImageUrl;
            if (!string.IsNullOrWhiteSpace(prewarmImg))
                _ = Converters.StringToImageSourceConverter.PrewarmPriorityUrlAsync(MalImageUrl.Normalize(prewarmImg));
            if (!string.IsNullOrWhiteSpace(handoffArgs.PreviewBannerUrl))
                _ = Converters.StringToImageSourceConverter.PrewarmPriorityUrlAsync(handoffArgs.PreviewBannerUrl);
            var preId = handoffArgs.Id;
            var preTitle = handoffArgs.Title;
            var preAnimeMode = handoffArgs.AnimeMode;
            _ = Task.Run(async () =>
            {
                try
                {
                    await new AnimeGeneralDetailsQuery().GetAnimeDetails(false, preId.ToString(), preTitle, preAnimeMode).ConfigureAwait(false);
                }
                catch { }
            });
        }

        try
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync(route);
                return true;
            }
            return false;
        }
        finally
        {
            lock (Sync)
            {
                _lastNavTick = Environment.TickCount64;
                _navigating = false;
            }
        }
    }
}

public class MauiMainViewModel : MainViewModelBase
{
    protected override void CurrentStatusStoryboardBegin()
    {
    }

    protected override void CurrentOffSubStatusStoryboardBegin()
    {
    }

    protected override void CurrentOffStatusStoryboardBegin()
    {
    }

    public override void Navigate(PageIndex index, object args = null)
    {
        string route = null;
        string query = null;
        bool isPushedList = false;

        switch (index)
        {
            // Tab roots
            case PageIndex.PageAnimeList:
            case PageIndex.PageSeasonal:
            case PageIndex.PageTopAnime:
            case PageIndex.PageMangaList:
            case PageIndex.PageTopManga:
            case PageIndex.PageMangaAdapted:
                isPushedList = (args is AnimeListPageNavigationArgs aArgs &&
                               !string.IsNullOrEmpty(aArgs.ListSource) &&
                               !string.Equals(aArgs.ListSource, Credentials.UserName, StringComparison.OrdinalIgnoreCase));
                if (isPushedList)
                {
                    route = "animelist";
                }
                else
                {
                    route = IsMangaWorkMode(index, args) ? "///manga" : "///anime";
                }
                query = BuildAnimeListQuery(index, args);
                break;
            case PageIndex.PageDiscover:
                route = "///discover";
                break;
            case PageIndex.PageMore:
                // The "more" tab now hosts the real MorePage hub directly.
                route = "///more";
                break;

            // Off-page (push) routes
            case PageIndex.PageAnimeDetails:
                if (args is AnimeDetailsPageNavigationArgs ad)
                {
                    MauiDetailsNavigationHandoff.Set(ad);
                    query = $"?id={ad.Id}&title={Uri.EscapeDataString(ad.Title ?? "")}";
                    if (!ad.AnimeMode)
                        query += "&manga=true";
                    if (ad.SourceTabIndex > 0)
                        query += $"&tab={ad.SourceTabIndex}";
                }
                else if (args is int idd)
                    query = $"?id={idd}";
                route = "animedetails";
                break;
            case PageIndex.PageSearch:
            case PageIndex.PageMangaSearch:
            case PageIndex.PageCharacterSearch:
            case PageIndex.PageSearchEverywhere:
                route = "search";
                if (args is SearchPageNavigationArgs sa)
                    query = $"?query={Uri.EscapeDataString(sa.Query ?? "")}&mode={(sa.Anime ? "anime" : "manga")}";
                break;
            case PageIndex.PageCalendar:
                route = "calendar";
                break;
            case PageIndex.PageProfile:
                route = "profile";
                if (args is ProfilePageNavigationArgs pa)
                    query = $"?user={Uri.EscapeDataString(pa.TargetUser ?? "")}";
                break;
            case PageIndex.PageLogIn:
                route = "login";
                break;
            case PageIndex.PageSettings:
                route = "settings";
                break;
            case PageIndex.PageRecomendations:
                route = "recommendations";
                break;
            case PageIndex.PageArticles:
            case PageIndex.PageNews:
                route = "articles";
                var articleMode = index == PageIndex.PageNews ? "News" : "Articles";
                if (args is MalArticlesPageNavigationArgs ma)
                {
                    articleMode = ma.WorkMode switch
                    {
                        ArticlePageWorkMode.News => "News",
                        ArticlePageWorkMode.AnnNews => "AnnNews",
                        _ => "Articles"
                    };
                }
                query = $"?mode={articleMode}";
                break;
            case PageIndex.PagePopularVideos:
                route = "videos";
                break;
            case PageIndex.PageForumIndex:
                if (args is ForumsTopicNavigationArgs ftn && !string.IsNullOrEmpty(ftn.TopicId))
                {
                    route = "forumtopic";
                    var topicParams = new System.Collections.Generic.List<string> { $"id={Uri.EscapeDataString(ftn.TopicId)}" };
                    if (ftn.TopicPage > 1)
                        topicParams.Add($"page={ftn.TopicPage}");
                    if (ftn.LastPost)
                        topicParams.Add("lastpost=true");
                    query = "?" + string.Join("&", topicParams);
                }
                else if (args is ForumsBoardNavigationArgs fbn)
                {
                    route = "forumboard";
                    if (fbn.AnimeId > 0)
                        query = $"?anime={Uri.EscapeDataString(fbn.AnimeId.ToString())}&title={Uri.EscapeDataString(fbn.AnimeTitle ?? "")}&manga={(fbn.IsAnimeBoard ? "false" : "true")}&page={fbn.PageNumber}";
                    else if (fbn.TargetBoard > (ForumBoards)0)
                        query = $"?board={Uri.EscapeDataString(((int)fbn.TargetBoard).ToString())}&page={fbn.PageNumber}";
                    else if (fbn.ClubId != null)
                        query = $"?club={Uri.EscapeDataString(fbn.ClubId)}&title={Uri.EscapeDataString(fbn.ClubName ?? "")}&page={fbn.PageNumber}";
                    else if (!string.IsNullOrWhiteSpace(fbn.Query))
                        query = $"?board={Uri.EscapeDataString(((int)(fbn.Scope ?? fbn.TargetBoard)).ToString())}&page={fbn.PageNumber}";
                }
                else
                {
                    route = "forums";
                }
                break;
            case PageIndex.PageHistory:
                route = "history";
                if (args is HistoryNavigationArgs ha && !string.IsNullOrEmpty(ha.Source))
                    query = $"?user={Uri.EscapeDataString(ha.Source)}";
                break;
            case PageIndex.PageFeeds:
                route = "feeds";
                break;
            case PageIndex.PageFriends:
                route = "friends";
                if (args is FriendsPageNavArgs fa && fa.TargetUser?.Name != null)
                    query = $"?user={Uri.EscapeDataString(fa.TargetUser.Name)}";
                break;
            case PageIndex.PageMessanging:
                route = "messaging";
                break;
            case PageIndex.PageMessageDetails:
                route = "messagedetails";
                if (args is MalMessageDetailsNavArgs mdn)
                {
                    switch (mdn.Arg)
                    {
                        case MalMessageModel thread when !string.IsNullOrEmpty(thread.ThreadId ?? thread.Id):
                            query = $"?id={Uri.EscapeDataString(thread.ThreadId ?? thread.Id)}" +
                                    $"&subject={Uri.EscapeDataString(thread.Subject ?? "")}";
                            break;
                        case MalComment comment:
                            // Profile comment: open the com-to-com thread, which the
                            // page rebuilds from ?id + ?to + ?comments=1.
                            query = $"?id={Uri.EscapeDataString(comment.ComToCom ?? string.Empty)}&subject=" +
                                    $"&to={Uri.EscapeDataString(comment.User?.Name ?? string.Empty)}&comments=1";
                            break;
                        default:
                            query = $"?id=0&subject={Uri.EscapeDataString(mdn.NewMessageTarget ?? "")}" +
                                    $"&to={Uri.EscapeDataString(mdn.NewMessageTarget ?? "")}";
                            break;
                    }
                }
                else
                {
                    query = "?id=0&subject=";
                }
                break;
            case PageIndex.PageClubIndex:
                route = "clubs";
                break;
            case PageIndex.PageClubDetails:
                route = "clubdetails";
                if (args is ClubDetailsPageNavArgs cdn)
                    query = $"?id={Uri.EscapeDataString(cdn.Id ?? string.Empty)}";
                break;
            case PageIndex.PageListComparison:
                route = "listcomparison";
                if (args is ListComparisonPageNavigationArgs lcn && lcn.CompareWith?.Name != null)
                    query = $"?user={Uri.EscapeDataString(lcn.CompareWith.Name)}";
                break;
            case PageIndex.PageNotificationHub:
                route = "notifications";
                break;
            case PageIndex.PageCharacterDetails:
                route = "character";
                if (args is CharacterDetailsNavigationArgs cn)
                    query = $"?id={cn.Id}";
                else if (args is int cid)
                    query = $"?id={cid}";
                break;
            case PageIndex.PageStaffDetails:
                route = "staff";
                if (args is StaffDetailsNaviagtionArgs sn)
                    query = $"?id={sn.Id}";
                else if (args is int sid)
                    query = $"?id={sid}";
                break;
            // PageAbout and PageMessageDetails: leave as no-op for now (settings/about opens via Settings page)
        }

        if (string.IsNullOrEmpty(route))
        {
            // A PageIndex without a case here is a silent no-op: the user taps
            // something and nothing happens. Make it loud instead.
            Console.WriteLine($"MALPLUS Navigate: no route mapped for PageIndex {index} (args={args?.GetType().Name ?? "null"})");
            return;
        }

        var final = string.IsNullOrEmpty(query) ? route : route + query;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (_navigating)
                return;
            _navigating = true;
            try
            {
                if (Shell.Current != null)
                {
                    // When navigating to a root section, clear any pushed pages (e.g. LogInPage, Settings)
                    // so we return cleanly to root and restore the shared bottom bar.
                    if (IsListRootPage(index) && !isPushedList && Shell.Current.Navigation?.NavigationStack != null)
                    {
                        while (Shell.Current.Navigation.NavigationStack.Count > 1)
                        {
                            await Shell.Current.Navigation.PopAsync(false);
                        }
                    }

                    if (IsListRootPage(index) && !isPushedList)
                        Views.AnimeListPage.SetPendingRootRoute(final);

                    if (AppShell.IsRootSectionLocation(final) && Shell.Current is AppShell appShell)
                    {
                        await appShell.SwitchRootTabAsync(final);
                    }
                    else
                    {
                        // Desktop shell: navigate with an absolute route so
                        // moving between pushed sibling pages (clubs ->
                        // forums) replaces the stack in ONE Shell transition
                        // instead of popping to the section root first
                        // (which flashed the anime list between peer pages).
                        // Android keeps relative pushes from MainTabsPage.
                        var target = final;
                        if (!target.StartsWith("/", StringComparison.Ordinal) &&
                            Shell.Current.CurrentPage is not Views.MainTabsPage)
                        {
                            var loc = Shell.Current.CurrentState?.Location?.OriginalString;
                            var segments = loc?.Split('/', StringSplitOptions.RemoveEmptyEntries);
                            if (segments != null && segments.Length > 0)
                                target = $"//{segments[0]}/{final}";
                        }

                        await Shell.Current.GoToAsync(target);
                        if (Shell.Current.CurrentPage is Views.AnimeListPage listPage)
                            listPage.ApplyRouteFromShell(final);
                        else
                            Views.AnimeListPage.ClearPendingRootRoute(final);
                    }
                }
            }
            catch (Exception ex)
            {
                Views.AnimeListPage.ClearPendingRootRoute(final);
                AppLog.Warn("MauiPlatformViewModels", $"MALPLUS Navigate failed for '{final}': {ex.GetType().Name} {ex.Message}");
            }
            finally
            {
                _navigating = false;
            }
        });
    }

    private new bool _navigating;

    private static bool IsListRootPage(PageIndex index)
        => index is PageIndex.PageAnimeList or PageIndex.PageSeasonal or PageIndex.PageTopAnime
            or PageIndex.PageMangaList or PageIndex.PageTopManga or PageIndex.PageMangaAdapted;

    private static bool IsMangaWorkMode(PageIndex index, object args)
    {
        if (args is AnimeListPageNavigationArgs a)
        {
            return a.WorkMode == AnimeListWorkModes.Manga ||
                   a.WorkMode == AnimeListWorkModes.TopManga ||
                   a.WorkMode == AnimeListWorkModes.MangaAdapted;
        }

        return index == PageIndex.PageMangaList ||
               index == PageIndex.PageTopManga ||
               index == PageIndex.PageMangaAdapted;
    }

    internal static string BuildAnimeListQuery(PageIndex index, object args)
    {
        // Anime list is a parameterised page (work mode, status, type).
        // Args may be AnimeListPageNavigationArgs (rich) or null.
        //
        // THIS IS THE ONLY PLACE THAT DECIDES WHAT STATE TRAVELS on a list route, and both
        // directions go through it. Opening a panel from More and coming back from a details page
        // both serialise here, so a field added below and on the args object round-trips without
        // anyone remembering a second place. Building the return query by hand is what dropped the
        // type and sent an Upcoming panel back to the General ranking.
        var sb = new System.Text.StringBuilder("?");
        if (args is AnimeListPageNavigationArgs a)
        {
            sb.Append("mode=").Append((int)a.WorkMode);
            // 'status' carries the StatusSelectorSelectedIndex (0=Watching..5=All);
            // only meaningful for the user Anime/Manga list modes.
            if (a.WorkMode == AnimeListWorkModes.Anime || a.WorkMode == AnimeListWorkModes.Manga)
            {
                if (a.StatusIndex.HasValue)
                    sb.Append("&status=").Append(a.StatusIndex.Value);
                if (!string.IsNullOrEmpty(a.ListSource))
                    sb.Append("&user=").Append(Uri.EscapeDataString(a.ListSource));
            }
            // Preserve the specific top/adapted type.
            string type = null;
            if (a.WorkMode == AnimeListWorkModes.TopAnime)
                type = a.TopWorkMode.ToString();
            else if (a.WorkMode == AnimeListWorkModes.TopManga)
                type = a.MangaTopWorkMode.ToString();
            else if (a.WorkMode == AnimeListWorkModes.MangaAdapted)
                type = a.MangaAdaptedWorkMode.ToString();
            if (type != null)
                sb.Append("&type=").Append(type);

            // The band, when this ranking has one. It was on the args and parsed back off the query,
            // but never emitted here, so it was lost on every trip through a route: pick Movies in
            // the ranking, open an entry, come back, and you were on the first band again. Only the
            // rankings that actually read bands carry it, which is why the args default to -1.
            if (a.TopRangeIndex >= 0)
                sb.Append("&range=").Append(a.TopRangeIndex);

            // Seasonal: name the season in the route. The details page registers this same args
            // object as its back navigation, so without it coming back from an anime has no idea
            // which season it was on and reopens whatever the current one is. Only carried when
            // there is one: entering Seasonal from the More menu passes none, and that is exactly
            // what makes it land on the current season.
            if (a.WorkMode == AnimeListWorkModes.SeasonalAnime && a.CurrSeason != null &&
                a.CurrSeason.Year > 0)
            {
                sb.Append("&year=").Append(a.CurrSeason.Year);
                sb.Append("&season=").Append(a.CurrSeason.Season);
            }
        }
        else
        {
            int mode = index switch
            {
                PageIndex.PageSeasonal => 1, // SeasonalAnime
                PageIndex.PageTopAnime => 3, // TopAnime
                PageIndex.PageMangaList => 2, // Manga
                PageIndex.PageTopManga => 4, // TopManga
                PageIndex.PageMangaAdapted => 7, // MangaAdapted
                _ => 0,
            };
            sb.Append("mode=").Append(mode);
        }
        return sb.ToString();
    }
}

public class MauiCssManager : MALPlus.XShared.Utils.CssManagerBase
{
    protected override string AccentColour => ThemeService.CurrentAccent.ToArgbHex();
    protected override string AccentColourLight => ThemeService.CurrentAccent.WithAlpha(0.85f).ToArgbHex();
    protected override string AccentColourDark => ThemeService.CurrentAccentPressed.ToArgbHex();
    protected override string NotifyFunction => "function notify(msg){}";
    protected override string ShadowsDefinition => "";
}

public class MauiSettingsViewModel : MALPlus.XShared.ViewModels.SettingsViewModelBase
{
    public MauiSettingsViewModel() : base() { }

    public override event SettingsNavigationRequest NavigationRequest
    {
        add { }
        remove { }
    }

    public override ICommand ReviewCommand => null;
    public override ICommand RequestNavigationCommand => null;

    public override void LoadCachedEntries()
    {
    }
}
