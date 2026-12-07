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
                ResourceLocator.NotificationsTaskManager.CallTask(BgTasks.Notifications);
                IsCallNotificationsButtonEnabled = false;
                await Task.Delay(60000);
                IsCallNotificationsButtonEnabled = true;
            }));

        private ICommand _resetSeenNotificationsCommand;

        public ICommand ResetSeenNotificationsCommand
            =>
            _resetSeenNotificationsCommand ??
            (_resetSeenNotificationsCommand = new RelayCommand(() =>
            {
                ResourceLocator.ApplicationDataService[nameof(RoamingDataTypes.ReadNotifications)] = string.Empty;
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
                Settings.EnableNotifications = value;
                if (value)
                    ResourceLocator.NotificationsTaskManager.StartTask(BgTasks.Notifications);
                else
                    ResourceLocator.NotificationsTaskManager.StopTask(BgTasks.Notifications);
            }
        }

        public bool NotificationCheckInRuntime
        {
            get => Settings.NotificationCheckInRuntime;
            set
            {
                Settings.NotificationCheckInRuntime = value;
                if (value)
                    ResourceLocator.SchdeuledJobsManger.StartJob(ScheduledJob.FetchNotifications, 5,
                        () => ResourceLocator.NotificationsTaskManager.CallTask(BgTasks.Notifications));
                else
                    ResourceLocator.SchdeuledJobsManger.StopJob(ScheduledJob.FetchNotifications);
            }
        }

        public int NotificationsRefreshTime
        {
            get => Settings.NotificationsRefreshTime;
            set => Settings.NotificationsRefreshTime = value;
        }

        public MalNotificationsTypes EnabledNotificationTypes
        {
            get => Settings.EnabledNotificationTypes;
            set
            {
                Settings.EnabledNotificationTypes = value;
                ResourceLocator.NotificationsTaskManager.StartTask(BgTasks.Notifications);
            }
        }

        #endregion Notifications
    }
}
