using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Settings = MALPlus.XShared.Utils.Settings;

namespace MALPlus.Services;

public sealed class MauiNotificationsTaskManager : INotificationsTaskManager
{
#if ANDROID
    private const int JobId = 7101;
    private const string ChannelAiringId = "malplus_airing";
    private const string ChannelMalId = "malplus_mal";
    private static bool _channelsCreated;
#endif

#if WINDOWS
    private Timer _windowsTimer;
    private static bool _windowsAppNotificationsRegistered;
#endif

    public void StartNotificationsTask()
    {
        if (!Settings.EnableNotifications)
        {
            StopNotificationsTask();
            return;
        }

#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            var scheduler = (Android.App.Job.JobScheduler)context.GetSystemService(Android.Content.Context.JobSchedulerService);
            if (scheduler == null)
                return;

            var intervalMinutes = Math.Max(15, Settings.NotificationsRefreshTime);
            var intervalMs = intervalMinutes * 60_000L;

            var component = new Android.Content.ComponentName(context, Java.Lang.Class.FromType(typeof(NotificationsJobService)));
            var builder = new Android.App.Job.JobInfo.Builder(JobId, component)
                .SetPeriodic(intervalMs)
                .SetRequiredNetworkType(Android.App.Job.NetworkType.Any)
                .SetPersisted(true);

            scheduler.Schedule(builder.Build());
            AppLog.Info("Notifications", $"Scheduled Android JobScheduler every {intervalMinutes}m");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Notifications", "StartNotificationsTask failed: " + ex.Message);
        }
#elif WINDOWS
        try
        {
            EnsureWindowsAppNotificationsRegistered();
            var interval = TimeSpan.FromMinutes(Math.Max(15, Settings.NotificationsRefreshTime));
            _windowsTimer?.Dispose();
            _windowsTimer = new Timer(_ =>
            {
                if (Settings.EnableNotifications)
                    _ = RunNotificationsCheckNowAsync(false);
            }, null, interval, interval);
            AppLog.Info("Notifications", $"Scheduled Windows polling timer every {interval.TotalMinutes}m");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Notifications", "Windows StartNotificationsTask failed: " + ex.Message);
        }
#endif
    }

    public void StopNotificationsTask()
    {
#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            var scheduler = (Android.App.Job.JobScheduler)context.GetSystemService(Android.Content.Context.JobSchedulerService);
            scheduler?.Cancel(JobId);
            AppLog.Info("Notifications", "Cancelled Android notification job");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Notifications", "StopNotificationsTask failed: " + ex.Message);
        }
#elif WINDOWS
        try
        {
            _windowsTimer?.Dispose();
            _windowsTimer = null;
        }
        catch { }
#endif
    }

    public void UpdateNotificationsSchedule()
    {
        if (Settings.EnableNotifications)
            StartNotificationsTask();
        else
            StopNotificationsTask();
    }

    public async Task<int> RunNotificationsCheckNowAsync(bool forceAiringCheck = false)
    {
        try
        {
            var alerts = await NotificationCheckService.CheckAndCollectAlertsAsync(forceAiringCheck).ConfigureAwait(false);
            if (alerts != null && alerts.Count > 0)
            {
                ShowAlerts(alerts);
                return alerts.Count;
            }
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Notifications", "RunNotificationsCheckNowAsync failed: " + ex.Message);
            return 0;
        }
    }

    public async Task<bool> EnsureNotificationPermissionAsync()
    {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            try
            {
                var status = await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    var current = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
                    if (current == PermissionStatus.Granted)
                        return current;
                    return await Permissions.RequestAsync<Permissions.PostNotifications>();
                });
                return status == PermissionStatus.Granted;
            }
            catch (Exception ex)
            {
                AppLog.Warn("Notifications", "Permission request failed: " + ex.Message);
                return false;
            }
        }
#endif
        return true;
    }

    public void ShowAlerts(IReadOnlyList<NotificationAlert> alerts)
    {
        if (alerts == null || alerts.Count == 0)
            return;

#if ANDROID
        ShowAndroidAlerts(alerts);
#elif WINDOWS
        ShowWindowsAlerts(alerts);
#endif
    }

#if ANDROID
    private static void EnsureChannels(Android.Content.Context context)
    {
        if (_channelsCreated || !OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var mgr = (Android.App.NotificationManager)context.GetSystemService(Android.Content.Context.NotificationService);
        if (mgr == null)
            return;

        var airingChannel = new Android.App.NotificationChannel(
            ChannelAiringId,
            "Airing Episodes",
            Android.App.NotificationImportance.Default)
        {
            Description = "Notifications when anime episodes on your list air"
        };

        var malChannel = new Android.App.NotificationChannel(
            ChannelMalId,
            "MAL Account Notifications",
            Android.App.NotificationImportance.Default)
        {
            Description = "Messages, forum replies, friend requests and account alerts"
        };

        mgr.CreateNotificationChannel(airingChannel);
        mgr.CreateNotificationChannel(malChannel);
        _channelsCreated = true;
    }

    private static void ShowAndroidAlerts(IReadOnlyList<NotificationAlert> alerts)
    {
        _ = Task.Run(() =>
        {
            try
            {
                var context = Android.App.Application.Context;
                if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
                    AndroidX.Core.Content.ContextCompat.CheckSelfPermission(context, Android.Manifest.Permission.PostNotifications)
                    != Android.Content.PM.Permission.Granted)
                {
                    return;
                }

                EnsureChannels(context);
                var mgr = AndroidX.Core.App.NotificationManagerCompat.From(context);

                foreach (var alert in alerts)
                {
                    var isAiring = alert.Type == MalNotificationsTypes.NowAiring;
                    var channelId = isAiring ? ChannelAiringId : ChannelMalId;
                    var notifId = Math.Abs((alert.Key ?? alert.Title ?? Guid.NewGuid().ToString()).GetHashCode());

                    var intent = new Android.Content.Intent(context, typeof(MainActivity));
                    intent.SetAction(Android.Content.Intent.ActionView);
                    intent.SetData(Android.Net.Uri.Parse(string.IsNullOrWhiteSpace(alert.DeepLink) ? "malplus://notifications" : alert.DeepLink));
                    intent.AddFlags(Android.Content.ActivityFlags.ClearTop | Android.Content.ActivityFlags.SingleTop);

                    var flags = Android.App.PendingIntentFlags.UpdateCurrent | Android.App.PendingIntentFlags.Immutable;
                    var pendingIntent = Android.App.PendingIntent.GetActivity(context, notifId, intent, flags);

                    var builder = new AndroidX.Core.App.NotificationCompat.Builder(context, channelId)
                        .SetSmallIcon(Resource.Drawable.ic_stat_malplus)
                        .SetColor(global::Android.Graphics.Color.ParseColor("#7C9BFF"))
                        .SetContentTitle(alert.Title ?? "MAL+")
                        .SetContentText(alert.Body ?? string.Empty)
                        .SetSubText(isAiring ? "Airing" : "Account")
                        .SetPriority(AndroidX.Core.App.NotificationCompat.PriorityDefault)
                        .SetAutoCancel(true)
                        .SetContentIntent(pendingIntent);

                    var poster = WidgetPosterCache.GetOrDownloadBitmap(alert.MalId, alert.ImageUrl, allowNetwork: true);
                    if (poster != null)
                    {
                        builder.SetLargeIcon(poster);
                        builder.SetStyle(new AndroidX.Core.App.NotificationCompat.BigPictureStyle()
                            .BigPicture(poster)
                            .SetBigContentTitle(alert.Title ?? "MAL+")
                            .SetSummaryText(alert.Body ?? string.Empty));
                    }
                    else
                    {
                        builder.SetStyle(new AndroidX.Core.App.NotificationCompat.BigTextStyle()
                            .BigText(alert.Body ?? string.Empty));
                    }

                    if (isAiring && alert.MalId > 0 && alert.Episode > 0)
                    {
                        var actionIntent = new Android.Content.Intent(context, typeof(NotificationActionReceiver));
                        actionIntent.SetAction(NotificationActionReceiver.ActionMarkWatched);
                        actionIntent.PutExtra(NotificationActionReceiver.ExtraMalId, alert.MalId);
                        actionIntent.PutExtra(NotificationActionReceiver.ExtraNotifId, notifId);
                        var actionPending = Android.App.PendingIntent.GetBroadcast(context, notifId + 1, actionIntent, flags);
                        builder.AddAction(Resource.Drawable.icon_check, $"Mark Ep {alert.Episode} watched", actionPending);
                    }

                    mgr.Notify(notifId, builder.Build());
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Notifications", "ShowAndroidAlerts failed: " + ex.Message);
            }
        });
    }
#endif

#if WINDOWS
    private static void EnsureWindowsAppNotificationsRegistered()
    {
        if (_windowsAppNotificationsRegistered)
            return;
        try
        {
            Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Register();
            _windowsAppNotificationsRegistered = true;
        }
        catch
        {
            // Unpackaged apps without an AppUserModelID or manifest may throw here; handled by fallback
        }
    }

    private static void ShowWindowsAlerts(IReadOnlyList<NotificationAlert> alerts)
    {
        EnsureWindowsAppNotificationsRegistered();
        var shownToast = false;
        try
        {
            if (_windowsAppNotificationsRegistered)
            {
                foreach (var alert in alerts)
                {
                    var builder = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
                        .AddText(alert.Title ?? "MAL+")
                        .AddText(alert.Body ?? string.Empty);
                    Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Show(builder.BuildNotification());
                    shownToast = true;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Notifications", "Windows AppNotification failed: " + ex.Message);
        }

        if (!shownToast && alerts.Count > 0)
        {
            var first = alerts[0];
            var summary = alerts.Count == 1
                ? $"{first.Title}: {first.Body}"
                : $"{alerts.Count} new notifications";
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try { ResourceLocator.SnackbarProvider?.ShowText(summary); } catch { }
            });
        }
    }
#endif
}
