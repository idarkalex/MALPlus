using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    /// <summary>
    /// Platfrom independent init chain
    /// </summary>
    public static class InitializationRoutines
    {
        public static TaskCompletionSource<bool> AwaitableCompletion { get; } =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public static TaskCompletionSource<bool> PrimaryTabReady { get; } =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public static void MarkPrimaryTabReady() => PrimaryTabReady.TrySetResult(true);

        public static async Task AwaitPrimaryTabReadyAsync(int timeoutMs = 4000)
        {
            if (PrimaryTabReady.Task.IsCompleted)
                return;
            await Task.WhenAny(PrimaryTabReady.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
        }

        public static async Task InitApp()
        {
            ResourceLocator.ConnectionInfoProvider.Init();
            Credentials.Init();
            if (!Settings.ContentFilterMigratedV081)
            {
                Settings.ContentFilter = ContentFilterMode.Mature;
                Settings.ContentFilterMigratedV081 = true;
            }
            // A dropped vault write must not cost the user their session: the refresh token
            // is enough to rebuild it.
            await Credentials.TryRestoreSessionAsync();
            // The forums and the rest of the community endpoints authenticate with the MAL
            // website cookies, not with the api token, so they need restoring too.
            if (Credentials.Authenticated)
                Credentials.TryRestoreWebSession();
            _ = FavouritesManager.LoadDataAsync();
            ViewModelLocator.ForumsMain.LoadPinnedTopics();

            var tokenTask = Credentials.Authenticated
                ? ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync()
                : Task.CompletedTask;
            // Legacy id_to_img cache is not needed for first frame; load in background.
            _ = Task.Run(AnimeImageQuery.Init);
            var englishTask = ResourceLocator.EnglishTitlesProvider.Init();
            // Read disk airing cache immediately (0 network storm) so initial cards show countdowns in ~10ms.
            var diskAiringTask = ResourceLocator.AiringInfoProvider.Init(cacheOnly: true);

            await Task.WhenAll(englishTask, diskAiringTask);

            var forceAiring = false;
            try
            {
                const string mandatoryKey = "AiringMandatoryLastRefresh";
                var lastMan = ResourceLocator.ApplicationDataService[mandatoryKey] as string;
                DateTime lastDt = DateTime.MinValue;
                if (!string.IsNullOrEmpty(lastMan) && DateTime.TryParse(lastMan, out var parsed)) lastDt = parsed;
                if (DateTime.UtcNow - lastDt > TimeSpan.FromMinutes(30))
                    forceAiring = true;
            } catch { }

            _ = Task.Run(async () =>
            {
                try { await tokenTask; } catch { }
            });

            // Phase 1 & 2 orchestrated around PrimaryTabReady:
            // - Default tab's library loads first when the default tab is Anime/Manga.
            // - Heavy background work (secondary libraries, seasonal warmer, AniList airing batch)
            //   waits until the primary tab is painted & stable.
            _ = Task.Run(async () =>
            {
                try
                {
                    if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName))
                    {
                        await tokenTask;
                        var defaultTab = (Settings.DefaultMenuTab ?? "anime").ToLowerInvariant();
                        if (defaultTab == "anime")
                        {
                            await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false);
                            await AwaitPrimaryTabReadyAsync(3500).ConfigureAwait(false);
                            await Task.Delay(300).ConfigureAwait(false);
                            await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Manga).GetLibrary(false);
                        }
                        else if (defaultTab == "manga")
                        {
                            await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Manga).GetLibrary(false);
                            await AwaitPrimaryTabReadyAsync(3500).ConfigureAwait(false);
                            await Task.Delay(300).ConfigureAwait(false);
                            await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false);
                        }
                        else if (defaultTab == "discover")
                        {
                            // Discover hydrates the Anime library stale-first directly from disk.
                            // Wait until Discover releases the splash before running network refreshes
                            // or loading the secondary Manga library.
                            await AwaitPrimaryTabReadyAsync(3800).ConfigureAwait(false);
                            var storage = ResourceLocator.AnimeLibraryDataStorage;
                            if (storage != null && (storage.AllLoadedAnimeItemAbstractions == null || storage.AllLoadedAnimeItemAbstractions.Count == 0))
                            {
                                var data = await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false).ConfigureAwait(false);
                                if (data != null && data.Count > 0 && storage.AllLoadedAnimeItemAbstractions.Count == 0)
                                {
                                    var auth = Credentials.Authenticated;
                                    var built = new List<AnimeItemAbstraction>(data.Count);
                                    foreach (var item in data)
                                        built.Add(new AnimeItemAbstraction(auth, item as MALPlus.Models.Models.Library.AnimeLibraryItemData));
                                    storage.AllLoadedAnimeItemAbstractions = built;
                                    storage.AllLoadedAuthAnimeItems = built;
                                    storage.HasLoadedAuthAnimeLibrary = true;
                                }
                            }
                            await Task.Delay(250).ConfigureAwait(false);
                            await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Manga).GetLibrary(false);
                        }
                        else
                        {
                            await AwaitPrimaryTabReadyAsync(5000).ConfigureAwait(false);
                            await Task.Delay(250).ConfigureAwait(false);
                            var animeTask = new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime).GetLibrary(false);
                            var mangaTask = new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Manga).GetLibrary(false);
                            await Task.WhenAll(animeTask, mangaTask);
                        }
                    }
                    else
                    {
                        await AwaitPrimaryTabReadyAsync(3500).ConfigureAwait(false);
                    }
                }
                catch (Exception e)
                {
                    CoreLog.Warn("InitializationRoutines", "Library preload failed: " + e.Message);
                }

                // Now that primary tab + libraries are settled, warm seasonal cache & network airing schedule.
                try { SeasonCacheWarmer.WarmInBackground(); } catch { }
                try
                {
                    await ResourceLocator.AiringInfoProvider.Init(cacheOnly: false, forceAiring);
                    ResourceLocator.AiringInfoProvider.NotifyUpdated();
                    await NotificationCheckService.RefreshWidgetSnapshotAsync().ConfigureAwait(false);
                } catch { }

                try
                {
                    var notifMgr = ResourceLocator.NotificationsTaskManager;
                    if (notifMgr != null)
                    {
                        if (Settings.EnableNotifications)
                        {
                            notifMgr.StartNotificationsTask();
                            if (Settings.NotificationCheckInRuntime)
                                await notifMgr.RunNotificationsCheckNowAsync(false).ConfigureAwait(false);
                        }
                        else
                        {
                            notifMgr.StopNotificationsTask();
                        }
                    }
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("InitializationRoutines", "Notifications init failed: " + ex.Message);
                }
            });

            ResourceLocator.HandyDataStorage.Init();
            AwaitableCompletion.TrySetResult(true);
        }
    }
}
