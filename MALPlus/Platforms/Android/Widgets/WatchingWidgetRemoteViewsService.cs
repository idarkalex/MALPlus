using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Widget;
using MALPlus.Services;
using MALPlus.XShared.BL;

namespace MALPlus.Platforms.Android.Widgets;

[Service(Permission = "android.permission.BIND_REMOTEVIEWS", Exported = false)]
public sealed class WatchingWidgetRemoteViewsService : RemoteViewsService
{
    public override IRemoteViewsFactory OnGetViewFactory(Intent intent)
    {
        return new WatchingWidgetRemoteViewsFactory(ApplicationContext);
    }
}

internal sealed class WatchingWidgetRemoteViewsFactory : Java.Lang.Object, RemoteViewsService.IRemoteViewsFactory
{
    private readonly Context _context;
    private List<WidgetWatchingItem> _items = new();

    public WatchingWidgetRemoteViewsFactory(Context context)
    {
        _context = context;
    }

    public int Count => _items.Count;
    public bool HasStableIds => true;
    public RemoteViews LoadingView => null;
    public int ViewTypeCount => 1;

    public void OnCreate() => LoadSnapshot();
    public void OnDataSetChanged() => LoadSnapshot();
    public void OnDestroy() => _items.Clear();

    public long GetItemId(int position)
        => position >= 0 && position < _items.Count ? _items[position].MalId : position;

    public RemoteViews GetViewAt(int position)
    {
        if (position < 0 || position >= _items.Count)
            return null;

        var item = _items[position];
        var rv = new RemoteViews(_context.PackageName, Resource.Layout.widget_watching_item);

        rv.SetTextViewText(Resource.Id.widget_watch_item_title, item.Title ?? string.Empty);
        var totalText = item.TotalEpisodes > 0 ? item.TotalEpisodes.ToString() : "?";
        var progressText = item.BehindCount > 0
            ? $"Ep {item.WatchedEpisodes} / {totalText} · {item.BehindCount} behind"
            : $"Ep {item.WatchedEpisodes} / {totalText}";
        rv.SetTextViewText(Resource.Id.widget_watch_item_progress, progressText);
        rv.SetTextColor(Resource.Id.widget_watch_item_progress, item.BehindCount > 0
            ? global::Android.Graphics.Color.ParseColor("#7C9BFF")
            : global::Android.Graphics.Color.ParseColor("#9AA3B2"));

        var poster = WidgetPosterCache.GetOrDownloadBitmap(item.MalId, item.ImgUrl, allowNetwork: true);
        if (poster != null)
            rv.SetImageViewBitmap(Resource.Id.widget_watch_item_poster, poster);
        else
            rv.SetImageViewResource(Resource.Id.widget_watch_item_poster, Resource.Mipmap.ic_launcher_malplus);

        var openFillIn = new Intent();
        openFillIn.PutExtra(WatchingWidgetProvider.ExtraMalId, item.MalId);
        openFillIn.PutExtra(WatchingWidgetProvider.ExtraActionType, WatchingWidgetProvider.ActionTypeOpen);
        rv.SetOnClickFillInIntent(Resource.Id.widget_watch_item_root, openFillIn);

        var plusFillIn = new Intent();
        plusFillIn.PutExtra(WatchingWidgetProvider.ExtraMalId, item.MalId);
        plusFillIn.PutExtra(WatchingWidgetProvider.ExtraActionType, WatchingWidgetProvider.ActionTypePlusOne);
        rv.SetOnClickFillInIntent(Resource.Id.widget_watch_plus1_btn, plusFillIn);

        return rv;
    }

    private void LoadSnapshot()
    {
        try
        {
            var path = System.IO.Path.Combine(FileSystem.AppDataDirectory, NotificationCheckService.WatchingWidgetCacheFile);
            if (!File.Exists(path))
            {
                _items = new List<WidgetWatchingItem>();
                return;
            }

            var json = File.ReadAllText(path);
            var snapshot = JsonSerializer.Deserialize<WidgetWatchingSnapshot>(json);
            _items = snapshot?.Items ?? new List<WidgetWatchingItem>();
        }
        catch (Exception ex)
        {
            AppLog.Warn("WatchingWidget", "LoadSnapshot failed: " + ex.Message);
            _items = new List<WidgetWatchingItem>();
        }
    }
}
