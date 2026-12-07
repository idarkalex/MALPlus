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




        public abstract void LoadCachedEntries();


    }
}