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
        #region Notifications

        private ICommand _SetNotificationsRefreshTimeCommand;

        public ICommand SetNotificationsRefreshTimeCommand
            =>
            _SetNotificationsRefreshTimeCommand ??
            (_SetNotificationsRefreshTimeCommand = new RelayCommand<int>(i => NotificationsRefreshTime = i));

        private ICommand _callBackgroundTaskCommand;

        public ICommand CallBackgroundTaskCommand
            =>
            _callBackgroundTaskCommand ??
            (_callBackgroundTaskCommand = new RelayCommand(async () =>
            {
                IsCallNotificationsButtonEnabled = false;
                try
                {
                    var mgr = ResourceLocator.NotificationsTaskManager;
                    if (mgr != null)
                    {
                        await mgr.EnsureNotificationPermissionAsync();
                        await mgr.RunNotificationsCheckNowAsync(true);
                    }
                }
                finally
                {
                    await Task.Delay(5000);
                    IsCallNotificationsButtonEnabled = true;
                }
            }));

        private ICommand _resetSeenNotificationsCommand;

        public ICommand ResetSeenNotificationsCommand
            =>
            _resetSeenNotificationsCommand ??
            (_resetSeenNotificationsCommand = new RelayCommand(() =>
            {
                var userKey = (Credentials.UserName ?? "guest").ToLowerInvariant();
                ResourceLocator.ApplicationDataService[nameof(RoamingDataTypes.ReadNotifications)] = string.Empty;
                ResourceLocator.ApplicationDataService[$"ReadNotifications_{userKey}"] = string.Empty;
                ResourceLocator.ApplicationDataService[$"ReadNotificationsSeeded_{userKey}"] = "0";
                ResourceLocator.ApplicationDataService[$"NotifiedAiringEpisodes_{userKey}"] = string.Empty;
                ResourceLocator.ApplicationDataService[$"NotifiedAiringEpisodesSeeded_{userKey}"] = "0";
            }));

        private bool _isCallNotificationsButtonEnabled = true;

        public bool IsCallNotificationsButtonEnabled
        {
            get => _isCallNotificationsButtonEnabled;
            set
            {
                _isCallNotificationsButtonEnabled = value;
                RaisePropertyChanged(() => IsCallNotificationsButtonEnabled);
            }
        }

        public bool EnableNotifications
        {
            get => Settings.EnableNotifications;
            set
            {
                if (Settings.EnableNotifications == value)
                    return;
                var wasEnabled = Settings.EnableNotifications;
                Settings.EnableNotifications = value;
                if (!wasEnabled && value)
                    MALPlus.XShared.BL.NotificationCheckService.ResetSeedsForCurrentUser();
                RaisePropertyChanged(() => EnableNotifications);
                ResourceLocator.NotificationsTaskManager?.UpdateNotificationsSchedule();
            }
        }

        public bool NotificationCheckInRuntime
        {
            get => Settings.NotificationCheckInRuntime;
            set
            {
                if (Settings.NotificationCheckInRuntime == value)
                    return;
                Settings.NotificationCheckInRuntime = value;
                RaisePropertyChanged(() => NotificationCheckInRuntime);
            }
        }

        public int NotificationsRefreshTime
        {
            get => Settings.NotificationsRefreshTime;
            set
            {
                if (Settings.NotificationsRefreshTime == value)
                    return;
                Settings.NotificationsRefreshTime = value;
                RaisePropertyChanged(() => NotificationsRefreshTime);
                ResourceLocator.NotificationsTaskManager?.UpdateNotificationsSchedule();
            }
        }

        public MalNotificationsTypes EnabledNotificationTypes
        {
            get => Settings.EnabledNotificationTypes;
            set
            {
                if (Settings.EnabledNotificationTypes == value)
                    return;
                Settings.EnabledNotificationTypes = value;
                RaisePropertyChanged(() => EnabledNotificationTypes);
            }
        }

        #endregion Notifications
    }
}
