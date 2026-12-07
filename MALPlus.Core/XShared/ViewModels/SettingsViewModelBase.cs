using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Utils;
using Settings = MALPlus.XShared.Utils.Settings;

namespace MALPlus.XShared.ViewModels
{
    public class SettingsPageEntry
    {
        public string Header { get; set; }
        public string Subtitle { get; set; }
        public SettingsSymbolsEnum Symbol { get; set; }
        public SettingsPageIndex PageType { get; set; }
    }


    public abstract partial class SettingsViewModelBase : ViewModelBase
    {
        public abstract event SettingsNavigationRequest NavigationRequest;

protected bool _cachedItemsLoaded;
protected ICommand _requestNavigationCommand;
        protected ICommand _reviewCommand;
        private ICommand _syncFavsCommand;

        public SettingsViewModelBase()
        {
            CachedEntries.CollectionChanged += (sender, args) =>
            {
                if (CachedEntries.Count == 0)
                {
                    EmptyCachedListVisiblity = true;
                }
            };
        }

        public abstract ICommand ReviewCommand { get; }

        public abstract ICommand RequestNavigationCommand { get; }

        public ICommand SyncFavsCommand => _syncFavsCommand ?? (_syncFavsCommand = new RelayCommand(async () =>
        {
            IsSyncFavsButtonEnabled = false;
            await new ProfileQuery().GetProfileData(true, true);
            IsSyncFavsButtonEnabled = true;
        }));

        public ObservableCollection<Tuple<AnimeListDisplayModes, string>> DisplayModes { get; } = new ObservableCollection
            <Tuple<AnimeListDisplayModes, string>>
        {
            new Tuple<AnimeListDisplayModes, string>(AnimeListDisplayModes.IndefiniteList, "Detailed List"),
            new Tuple<AnimeListDisplayModes, string>(AnimeListDisplayModes.IndefiniteGrid, "Grid"),
            new Tuple<AnimeListDisplayModes, string>(AnimeListDisplayModes.IndefiniteCompactList, "Compact List")
        };

        public virtual List<SettingsPageEntry> SettingsPages { get; } = new List<SettingsPageEntry>
        {
            new SettingsPageEntry
            {
                Header = "General",
                Subtitle = "Default filters, theme etc.",
                Symbol = SettingsSymbolsEnum.Setting,
                PageType = SettingsPageIndex.General
            },
            new SettingsPageEntry
            {
                Header = "Caching",
                Subtitle = "Cached data and caching options.",
                Symbol = SettingsSymbolsEnum.SaveLocal,
                PageType = SettingsPageIndex.Caching
            },
            new SettingsPageEntry
            {
                Header = "Calendar",
                Subtitle = "Build options, behaviours etc.",
                Symbol = SettingsSymbolsEnum.CalendarWeek,
                PageType = SettingsPageIndex.Calendar
            },
            new SettingsPageEntry
            {
                Header = "Articles&news",
                Subtitle = "Article&news view settings and live tiles.",
                Symbol = SettingsSymbolsEnum.PreviewLink,
                PageType = SettingsPageIndex.Articles
            },
            new SettingsPageEntry
            {
                Header = "Friends feeds",
                Subtitle = "Customize friends feeds behaviour.",
                Symbol = SettingsSymbolsEnum.ContactInfo,
                PageType = SettingsPageIndex.Feeds
            },
            new SettingsPageEntry
            {
                Header = "Notifications",
                Subtitle = "Notifications types, polling frequency...",
                Symbol = SettingsSymbolsEnum.Important,
                PageType = SettingsPageIndex.Notifications
            },
            new SettingsPageEntry
            {
                Header = "About",
                Subtitle = "Github repo, donations etc.",
                Symbol = SettingsSymbolsEnum.Manage,
                PageType = SettingsPageIndex.About
            },
            new SettingsPageEntry
            {
                Header = "Account",
                Subtitle = "MyAnimelist authentication.",
                Symbol = SettingsSymbolsEnum.Contact,
                PageType = SettingsPageIndex.LogIn
            },
            new SettingsPageEntry
            {
                Header = "Ads",
                Subtitle = "Support me with ads on demand...",
                Symbol = SettingsSymbolsEnum.SwitchApps,
                PageType = SettingsPageIndex.Ads
            },
            new SettingsPageEntry
            {
                Header = "Miscellaneous",
                Subtitle = "Review popup settings...",
                Symbol = SettingsSymbolsEnum.Placeholder,
                PageType = SettingsPageIndex.Misc
            }
        };



        public bool IsCachingEnabled
        {
            get => Settings.IsCachingEnabled;
            set => Settings.IsCachingEnabled = value;
        }

        public bool CalendarStartOnToday
        {
            get => Settings.CalendarStartOnToday;
            set
            {
                Settings.CalendarStartOnToday = value;
                RaisePropertyChanged();
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool CalendarRemoveEmptyDays
        {
            get => Settings.CalendarRemoveEmptyDays;
            set
            {
                Settings.CalendarRemoveEmptyDays = value;
                RaisePropertyChanged();
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool CalendarStartOnSummary => !Settings.CalendarStartOnToday;

        /// <summary>
        ///     "Start week on" reads as a choice, not a switch: the picker shows the day itself,
        ///     which is what the row is about, and there is no second label to keep in step with
        ///     it. Index 0 is Sunday (the default), 1 is Monday.
        /// </summary>
        public IReadOnlyList<string> CalendarWeekStartOptions { get; } = new[] { "Sunday", "Monday" };

        public int CalendarWeekStartIndex
        {
            get => Settings.CalendarSwitchMonSun ? 1 : 0;
            set
            {
                var mondayFirst = value == 1;
                if (Settings.CalendarSwitchMonSun == mondayFirst)
                    return;
                Settings.CalendarSwitchMonSun = mondayFirst;
                RaisePropertyChanged();
                InvalidateSettings(resetData: false, refreshTitles: false);
            }
        }

        public bool CalendarPullExactAiringTime
        {
            get => Settings.CalendarPullExactAiringTime;
            set => Settings.CalendarPullExactAiringTime = value;
        }

        public bool EnableSwipeToIncDec
        {
            get => Settings.EnableSwipeToIncDec;
            set => Settings.EnableSwipeToIncDec = value;
        }

        public bool ReverseSwipingDirection
        {
            get => Settings.ReverseSwipingDirection;
            set => Settings.ReverseSwipingDirection = value;
        }

        public bool DetailsListReviewsView
        {
            get => Settings.DetailsListReviewsView;
            set => Settings.DetailsListReviewsView = value;
        }

        public bool DetailsListRecomsView
        {
            get => Settings.DetailsListRecomsView;
            set => Settings.DetailsListRecomsView = value;
        }

        public bool ShowPriorities
        {
            get => Settings.ShowPriorities;
            set => Settings.ShowPriorities = value;
        }

        public bool ShowLowPriorities
        {
            get => Settings.ShowLowPriorities;
            set => Settings.ShowLowPriorities = value;
        }

        public bool ArticlesLaunchExternalLinks
        {
            get => Settings.ArticlesLaunchExternalLinks;
            set => Settings.ArticlesLaunchExternalLinks = value;
        }

        public bool ArticlesDisplayScrollBar
        {
            get => Settings.ArticlesDisplayScrollBar;
            set => Settings.ArticlesDisplayScrollBar = value;
        }

        public static Action OnAmoledThemeChanged { get; set; }

        public List<string> AppThemeOptions { get; } = new()
        {
            "Midnight Blue",
            "Dark AMOLED",
            "Real Dark AMOLED",
            "AMOLED Crimson",
            "Crimson Night",
            "Emerald Forest",
            "Violet Dusk",
            "Sakura Night",
            "Amber Obsidian",
            "Cyber Cyan",
            "Nordic Slate"
        };

        public int AppThemeIndex
        {
            get => Settings.AppTheme;
            set
            {
                if (Settings.AppTheme == value)
                    return;

                Settings.AppTheme = value;
                RaisePropertyChanged(() => AppThemeIndex);
                RaisePropertyChanged(() => DarkThemeAmoled);
                RaisePropertyChanged(() => DarkThemeAmoledRealDark);
                OnAmoledThemeChanged?.Invoke();
            }
        }

        public bool DarkThemeAmoled
        {
            get => Settings.DarkThemeAmoled;
            set
            {
                if (Settings.DarkThemeAmoled == value)
                    return;

                Settings.DarkThemeAmoled = value;
                RaisePropertyChanged(() => DarkThemeAmoled);
                OnAmoledThemeChanged?.Invoke();
            }
        }

        public bool DarkThemeAmoledRealDark
        {
            get => Settings.DarkThemeAmoledRealDark;
            set
            {
                if (Settings.DarkThemeAmoledRealDark == value)
                    return;

                Settings.DarkThemeAmoledRealDark = value;
                RaisePropertyChanged(() => DarkThemeAmoledRealDark);
                OnAmoledThemeChanged?.Invoke();
            }
        }

        public bool PreferEnglishTitles
        {
            get => Settings.PreferEnglishTitles;
            set
            {
                if (Settings.PreferEnglishTitles == value)
                    return;

                Settings.PreferEnglishTitles = value;
                RaisePropertyChanged(() => PreferEnglishTitles);
                InvalidateSettings(resetData: false, refreshTitles: true);
            }
        }

        /// <summary>
        ///     Which content tiers the app is allowed to show. Defaults to the strictest, which is what
        ///     the app has always done, so nothing appears that did not appear before the setting.
        /// </summary>
        public ContentFilterMode ContentFilter
        {
            get => Settings.ContentFilter;
            set => Settings.ContentFilter = value;
        }

        /// <summary>
        ///     The same three choices as an index, because a picker binds to a number and not to an
        ///     enum name.
        /// </summary>
        /// <remarks>
        ///     The enum order IS the order the picker shows, and the two have to stay in step: Safe is
        ///     the first entry in the picker and also the value the app falls back to, so a bad index
        ///     lands on the strict one rather than on something the reader did not choose.
        /// </remarks>
        public int ContentFilterIndex
        {
            get => (int)Settings.ContentFilter;
            set
            {
                if (value < (int)ContentFilterMode.Safe || value > (int)ContentFilterMode.Unfiltered)
                    value = (int)ContentFilterMode.Mature;
                if (Settings.ContentFilter != (ContentFilterMode)value)
                {
                    Settings.ContentFilter = (ContentFilterMode)value;
                    RaisePropertyChanged(() => ContentFilterIndex);
                    RaisePropertyChanged(() => ContentFilter);
                    InvalidateSettings(resetData: true, refreshTitles: false);
                }
            }
        }

        public bool MakeGridItemsSmaller
        {
            get => Settings.MakeGridItemsSmaller;
            set => Settings.MakeGridItemsSmaller = value;
        }

        /// <summary>
        ///     Which anime/manga details header to show (1=FramedPoster, 6=TopBanner, 8=Compact).
        /// </summary>
        public int HeroLayoutIndex
        {
            get
            {
                var v = Settings.HeroLayout;
                return (v == 1 || v == 6 || v == 8) ? v : 1;
            }
            set
            {
                if (value != 1 && value != 6 && value != 8)
                    value = 1;
                if (Settings.HeroLayout != value)
                {
                    Settings.HeroLayout = value;
                    RaisePropertyChanged(() => HeroLayoutIndex);
                }
            }
        }

        public bool SyncFavsFromTimeToTime
        {
            get => Settings.SyncFavsFromTimeToTime;
            set => Settings.SyncFavsFromTimeToTime = value;
        }

        public bool EnsureRandomizerAlwaysSelectsWinner
        {
            get => Settings.EnsureRandomizerAlwaysSelectsWinner;
            set => Settings.EnsureRandomizerAlwaysSelectsWinner = value;
        }

        public bool EnableImageCache
        {
            get => Settings.EnableImageCache;
            set => Settings.EnableImageCache = value;
        }

        public bool PullPeekPostsOnStartup
        {
            get => Settings.PullPeekPostsOnStartup;
            set => Settings.PullPeekPostsOnStartup = value;
        }

        public bool ForumsSearchOnCopy
        {
            get => Settings.ForumsSearchOnCopy;
            set => Settings.ForumsSearchOnCopy = value;
        }

        public AnimeStatus DefaultStatusAfterAdding
        {
            get => Settings.DefaultStatusAfterAdding;
            set => Settings.DefaultStatusAfterAdding = value;
        }

        public bool ForceSearchIntoOffPage
        {
            get => Settings.ForceSearchIntoOffPage;
            set => Settings.ForceSearchIntoOffPage = value;
        }

        public bool WatchedEpsPromptEnable
        {
            get => Settings.WatchedEpsPromptEnable;
            set => Settings.WatchedEpsPromptEnable = value;
        }

        public bool WatchedEpsPromptProceedOnDisabled
        {
            get => Settings.WatchedEpsPromptProceedOnDisabled;
            set => Settings.WatchedEpsPromptProceedOnDisabled = value;
        }

        public bool StatusPromptEnable
        {
            get => Settings.StatusPromptEnable;
            set => Settings.StatusPromptEnable = value;
        }

        public bool StatusPromptProceedOnDisabled
        {
            get => Settings.StatusPromptProceedOnDisabled;
            set => Settings.StatusPromptProceedOnDisabled = value;
        }

        public bool EnableShareButton
        {
            get => Settings.EnableShareButton;
            set
            {
                Settings.EnableShareButton = value;
                RaisePropertyChanged();
            }
        }

        public int ShareTimerDuration
        {
            get => Settings.ShareTimerDuration;
            set
            {
                Settings.ShareTimerDuration = value;
                RaisePropertyChanged();
            }
        }

        public string ShareTemplateWatched
        {
            get => Settings.ShareTemplateWatched;
            set
            {
                Settings.ShareTemplateWatched = value;
                RaisePropertyChanged();
            }
        }

        public string ShareTemplateRead
        {
            get => Settings.ShareTemplateRead;
            set
            {
                Settings.ShareTemplateRead = value;
                RaisePropertyChanged();
            }
        }

        public string ShareTemplateCompleted
        {
            get => Settings.ShareTemplateCompleted;
            set
            {
                Settings.ShareTemplateCompleted = value;
                RaisePropertyChanged();
            }
        }

        public string ShareTemplateRecommend
        {
            get => Settings.ShareTemplateRecommend;
            set
            {
                Settings.ShareTemplateRecommend = value;
                RaisePropertyChanged();
            }
        }

        public string ShareCustomSuffix
        {
            get => Settings.ShareCustomSuffix;
            set
            {
                Settings.ShareCustomSuffix = value;
                RaisePropertyChanged();
            }
        }

        public void ResetShareTemplatesToDefault()
        {
            ShareTimerDuration = Settings.DefaultShareTimerDuration;
            ShareTemplateWatched = Settings.DefaultShareTemplateWatched;
            ShareTemplateRead = Settings.DefaultShareTemplateRead;
            ShareTemplateCompleted = Settings.DefaultShareTemplateCompleted;
            ShareTemplateRecommend = Settings.DefaultShareTemplateRecommend;
            ShareCustomSuffix = Settings.DefaultShareCustomSuffix;
        }

        public bool DisplayUnsetScores
        {
            get => Settings.DisplayUnsetScores;
            set => Settings.DisplayUnsetScores = value;
        }

        public bool HideGlobalScoreInDetailsWhenNotRated
        {
            get => Settings.HideGlobalScoreInDetailsWhenNotRated;
            set => Settings.HideGlobalScoreInDetailsWhenNotRated = value;
        }

        public bool DontAskToMoveOnHoldEntries
        {
            get => Settings.DontAskToMoveOnHoldEntries;
            set => Settings.DontAskToMoveOnHoldEntries = value;
        }

        public bool HideDecrementButtons
        {
            get => Settings.HideDecrementButtons;
            set => Settings.HideDecrementButtons = value;
        }

        public bool SqueezeOneMoreGridItem
        {
            get => Settings.SqueezeOneMoreGridItem;
            set => Settings.SqueezeOneMoreGridItem = value;
        }

        public bool MangaFocusVolumes
        {
            get => Settings.MangaFocusVolumes;
            set
            {
                if (Settings.MangaFocusVolumes == value) return;
                Settings.MangaFocusVolumes = value;
                RaisePropertyChanged(() => MangaFocusVolumes);
                InvalidateSettings(resetData: false, refreshTitles: false);
                try
                {
                    var storage = ResourceLocator.AnimeLibraryDataStorage;
                    if (storage != null)
                    {
                        if (storage.AllLoadedMangaItemAbstractions != null)
                        {
                            foreach (var item in storage.AllLoadedMangaItemAbstractions)
                            {
                                if (item?.LoadedModel == true)
                                    item.ViewModel?.MangaFocusChanged(value);
                            }
                        }
                        if (storage.OthersAbstractions != null)
                        {
                            foreach (var pair in storage.OthersAbstractions)
                            {
                                if (pair.Value?.Item2 != null)
                                {
                                    foreach (var item in pair.Value.Item2)
                                    {
                                        if (item?.LoadedModel == true)
                                            item.ViewModel?.MangaFocusChanged(value);
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("SettingsViewModelBase", "MALPLUS MangaFocusVolumes update failed: " + ex.Message);
                }
            }
        }

        public bool MalApiDependatedntSectionsVisibility
            => Settings.SelectedApiType == ApiType.Mal;

        public bool HumApiDependatedntSectionsEnabled
            => Settings.SelectedApiType != ApiType.Mal;

        public abstract void LoadCachedEntries();


    }
}