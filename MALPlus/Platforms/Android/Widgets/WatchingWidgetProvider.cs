using System;
using System.Threading.Tasks;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;

namespace MALPlus.Platforms.Android.Widgets;

[BroadcastReceiver(Label = "MAL+ Continue Watching", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData("android.appwidget.provider", Resource = "@xml/watching_widget_info")]
public sealed class WatchingWidgetProvider : AppWidgetProvider
{
    public const string ActionRefresh = "com.idarkalex.malplus.WATCHING_WIDGET_REFRESH";
    public const string ActionItemClick = "com.idarkalex.malplus.WATCHING_WIDGET_ITEM_CLICK";
    public const string ExtraActionType = "action_type";
    public const string ExtraMalId = "mal_id";
    public const string ActionTypePlusOne = "plus1";
    public const string ActionTypeOpen = "open";

    public override void OnUpdate(Context context, AppWidgetManager appWidgetManager, int[] appWidgetIds)
    {
        if (context == null || appWidgetManager == null || appWidgetIds == null)
            return;

        foreach (var widgetId in appWidgetIds)
            UpdateAppWidget(context, appWidgetManager, widgetId);

        base.OnUpdate(context, appWidgetManager, appWidgetIds);
    }

    public override void OnReceive(Context context, Intent intent)
    {
        base.OnReceive(context, intent);
    }

    internal static void HandleInternalAction(BroadcastReceiver receiver, Context context, Intent intent)
    {
        if (context == null || intent == null)
            return;

        if (string.Equals(intent.Action, ActionRefresh, StringComparison.Ordinal))
        {
            var pending = receiver.GoAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!AppServices.IsBuilt)
                        MauiViewModelLocator.RegisterDependencies();

                    await NotificationCheckService.RefreshWatchingWidgetSnapshotAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("WatchingWidget", "Refresh failed: " + ex.Message);
                }
                finally
                {
                    NotifyDataChanged(context);
                    pending?.Finish();
                }
            });
            return;
        }

        if (string.Equals(intent.Action, ActionItemClick, StringComparison.Ordinal))
        {
            var malId = intent.GetIntExtra(ExtraMalId, 0);
            var actionType = intent.GetStringExtra(ExtraActionType);
            if (malId <= 0)
                return;

            if (string.Equals(actionType, ActionTypePlusOne, StringComparison.Ordinal))
            {
                var pending = receiver.GoAsync();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (!AppServices.IsBuilt)
                            MauiViewModelLocator.RegisterDependencies();

                        await NotificationCheckService.TryIncrementWatchedEpisodeAsync(malId).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("WatchingWidget", "PlusOne failed: " + ex.Message);
                    }
                    finally
                    {
                        NotifyDataChanged(context);
                        pending?.Finish();
                    }
                });
            }
            else
            {
                var openIntent = new Intent(context, typeof(MainActivity));
                openIntent.SetAction(Intent.ActionView);
                openIntent.SetData(global::Android.Net.Uri.Parse($"malplus://animedetails?id={malId}&manga=false"));
                openIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
                context.StartActivity(openIntent);
            }
        }
    }

    public static void NotifyDataChanged(Context context)
    {
        if (context == null)
            return;
        try
        {
            var mgr = AppWidgetManager.GetInstance(context);
            var cn = new ComponentName(context, Java.Lang.Class.FromType(typeof(WatchingWidgetProvider)));
            var ids = mgr?.GetAppWidgetIds(cn);
            if (ids != null && ids.Length > 0)
                mgr.NotifyAppWidgetViewDataChanged(ids, Resource.Id.widget_watch_list);
        }
        catch (Exception ex)
        {
            AppLog.Warn("WatchingWidget", "NotifyDataChanged failed: " + ex.Message);
        }
    }

    private static void UpdateAppWidget(Context context, AppWidgetManager appWidgetManager, int widgetId)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_watching);

        var serviceIntent = new Intent(context, typeof(WatchingWidgetRemoteViewsService));
        serviceIntent.PutExtra(AppWidgetManager.ExtraAppwidgetId, widgetId);
        serviceIntent.SetData(global::Android.Net.Uri.Parse(serviceIntent.ToUri(IntentUriType.Scheme)));
        views.SetRemoteAdapter(Resource.Id.widget_watch_list, serviceIntent);
        views.SetEmptyView(Resource.Id.widget_watch_list, Resource.Id.widget_watch_empty);

        var headerIntent = new Intent(context, typeof(MainActivity));
        headerIntent.SetAction(Intent.ActionView);
        headerIntent.SetData(global::Android.Net.Uri.Parse("malplus://animelist"));
        headerIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var headerPending = PendingIntent.GetActivity(
            context, 7301, headerIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        views.SetOnClickPendingIntent(Resource.Id.widget_watch_title, headerPending);

        var refreshIntent = new Intent(context, typeof(WatchingWidgetInternalReceiver));
        refreshIntent.SetAction(ActionRefresh);
        var refreshPending = PendingIntent.GetBroadcast(
            context, 7302, refreshIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        views.SetOnClickPendingIntent(Resource.Id.widget_watch_refresh_btn, refreshPending);

        var templateIntent = new Intent(context, typeof(WatchingWidgetInternalReceiver));
        templateIntent.SetAction(ActionItemClick);
        var mutableFlag = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? PendingIntentFlags.Mutable
            : PendingIntentFlags.UpdateCurrent;
        var itemPendingTemplate = PendingIntent.GetBroadcast(
            context, 7303, templateIntent,
            PendingIntentFlags.UpdateCurrent | mutableFlag);
        views.SetPendingIntentTemplate(Resource.Id.widget_watch_list, itemPendingTemplate);

        appWidgetManager.UpdateAppWidget(widgetId, views);
    }
}

/// <summary>Non-exported receiver for internal widget PendingIntents so external apps cannot spoof +1 or refresh broadcasts.</summary>
[BroadcastReceiver(Exported = false)]
public sealed class WatchingWidgetInternalReceiver : BroadcastReceiver
{
    public override void OnReceive(Context context, Intent intent)
    {
        WatchingWidgetProvider.HandleInternalAction(this, context, intent);
    }
}
