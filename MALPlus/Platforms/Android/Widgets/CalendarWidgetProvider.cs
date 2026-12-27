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

[BroadcastReceiver(Label = "MAL+ Airing Calendar", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate, ActionRefresh })]
[MetaData("android.appwidget.provider", Resource = "@xml/calendar_widget_info")]
public sealed class CalendarWidgetProvider : AppWidgetProvider
{
    public const string ActionRefresh = "com.idarkalex.malplus.WIDGET_REFRESH";

    public override void OnUpdate(Context context, AppWidgetManager appWidgetManager, int[] appWidgetIds)
    {
        if (context == null || appWidgetManager == null || appWidgetIds == null)
            return;

        foreach (var widgetId in appWidgetIds)
        {
            UpdateAppWidget(context, appWidgetManager, widgetId);
        }

        base.OnUpdate(context, appWidgetManager, appWidgetIds);
    }

    public override void OnReceive(Context context, Intent intent)
    {
        base.OnReceive(context, intent);

        if (context == null || intent == null)
            return;

        if (string.Equals(intent.Action, ActionRefresh, StringComparison.Ordinal))
        {
            var pending = GoAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!AppServices.IsBuilt)
                        MauiViewModelLocator.RegisterDependencies();

                    await NotificationCheckService.CheckAndCollectAlertsAsync(forceAiringRefresh: true).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("CalendarWidget", "Refresh failed: " + ex.Message);
                }
                finally
                {
                    NotifyDataChanged(context);
                    pending?.Finish();
                }
            });
        }
    }

    public static void NotifyDataChanged(Context context)
    {
        if (context == null)
            return;
        try
        {
            var mgr = AppWidgetManager.GetInstance(context);
            var cn = new ComponentName(context, Java.Lang.Class.FromType(typeof(CalendarWidgetProvider)));
            var ids = mgr?.GetAppWidgetIds(cn);
            if (ids != null && ids.Length > 0)
            {
                mgr.NotifyAppWidgetViewDataChanged(ids, Resource.Id.widget_list);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("CalendarWidget", "NotifyDataChanged failed: " + ex.Message);
        }
    }

    private static void UpdateAppWidget(Context context, AppWidgetManager appWidgetManager, int widgetId)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_calendar);

        // Bind ListView to RemoteViewsService
        var serviceIntent = new Intent(context, typeof(CalendarWidgetRemoteViewsService));
        serviceIntent.PutExtra(AppWidgetManager.ExtraAppwidgetId, widgetId);
        serviceIntent.SetData(global::Android.Net.Uri.Parse(serviceIntent.ToUri(IntentUriType.Scheme)));
        views.SetRemoteAdapter(Resource.Id.widget_list, serviceIntent);
        views.SetEmptyView(Resource.Id.widget_list, Resource.Id.widget_empty);

        // Header tap -> open CalendarPage
        var calendarIntent = new Intent(context, typeof(MainActivity));
        calendarIntent.SetAction(Intent.ActionView);
        calendarIntent.SetData(global::Android.Net.Uri.Parse("malplus://calendar?mode=mine"));
        calendarIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var headerPending = PendingIntent.GetActivity(
            context, 7201, calendarIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        views.SetOnClickPendingIntent(Resource.Id.widget_title, headerPending);

        // Refresh button tap -> broadcast ActionRefresh
        var refreshIntent = new Intent(context, typeof(CalendarWidgetProvider));
        refreshIntent.SetAction(ActionRefresh);
        var refreshPending = PendingIntent.GetBroadcast(
            context, 7202, refreshIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        views.SetOnClickPendingIntent(Resource.Id.widget_refresh_btn, refreshPending);

        // Item click template -> MainActivity ActionView (Mutable required for fillInIntent on API 31+)
        var itemTemplateIntent = new Intent(context, typeof(MainActivity));
        itemTemplateIntent.SetAction(Intent.ActionView);
        itemTemplateIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var mutableFlag = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? PendingIntentFlags.Mutable
            : PendingIntentFlags.UpdateCurrent;
        var itemPendingTemplate = PendingIntent.GetActivity(
            context, 7203, itemTemplateIntent,
            PendingIntentFlags.UpdateCurrent | mutableFlag);
        views.SetPendingIntentTemplate(Resource.Id.widget_list, itemPendingTemplate);

        appWidgetManager.UpdateAppWidget(widgetId, views);
    }
}
