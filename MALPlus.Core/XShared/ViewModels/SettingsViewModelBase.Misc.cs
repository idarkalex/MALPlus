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
    public abstract partial class SettingsViewModelBase
    {
        #region RecentlyMovedToMvvm

        private readonly ObservableCollection<CachedEntryModel> _cachedEntries =
            new ObservableCollection<CachedEntryModel>();

        public ObservableCollection<CachedEntryModel> CachedEntries
        {
            get
            {
                LoadCachedEntries();
                return _cachedEntries;
            }
        }

        private bool _emptyCachedListVisiblity;

        public bool EmptyCachedListVisiblity
        {
            get => _emptyCachedListVisiblity;
            set
            {
                _emptyCachedListVisiblity = value;
                RaisePropertyChanged(() => EmptyCachedListVisiblity);
            }
        }

        private bool _removeAllCachedDataButtonVisibility;

        public bool RemoveAllCachedDataButtonVisibility
        {
            get => _removeAllCachedDataButtonVisibility;
            set
            {
                _removeAllCachedDataButtonVisibility = value;
                RaisePropertyChanged(() => RemoveAllCachedDataButtonVisibility);
            }
        }

        private string _totalFilesCached = "N/A";

        public string TotalFilesCached
        {
            get => _totalFilesCached;
            set
            {
                _totalFilesCached = value;
                RaisePropertyChanged(() => TotalFilesCached);
            }
        }

        private bool _isSyncFavsButtonEnabled = true;

        public bool IsSyncFavsButtonEnabled
        {
            get => _isSyncFavsButtonEnabled;
            set
            {
                _isSyncFavsButtonEnabled = value;
                RaisePropertyChanged(() => IsSyncFavsButtonEnabled);
            }
        }

        #endregion RecentlyMovedToMvvm

        #region Ads

        public event EmptyEventHander OnAdsMinutesPerDayChanged;

        public bool AdsEnable
        {
            get => Settings.AdsEnable;
            set
            {
                Settings.AdsEnable = value;
                ViewModelLocator.GeneralHamburger.UpdateBottomMargin();
                OnAdsMinutesPerDayChanged?.Invoke();
            }
        }

        public int AdsSecondsPerDay
        {
            get => Settings.AdsSecondsPerDay;
            set
            {
                Settings.AdsSecondsPerDay = value;
                OnAdsMinutesPerDayChanged?.Invoke();
            }
        }

        #endregion Ads

        #region Feeds

        public bool FeedsIncludePinnedProfiles
        {
            get => Settings.FeedsIncludePinnedProfiles;
            set => Settings.FeedsIncludePinnedProfiles = value;
        }

        public int FeedsMaxEntries
        {
            get => Settings.FeedsMaxEntries;
            set => Settings.FeedsMaxEntries = value;
        }

        public int FeedsMaxEntryAge
        {
            get => Settings.FeedsMaxEntryAge;
            set => Settings.FeedsMaxEntryAge = value;
        }

        #endregion Feeds
    }
}
