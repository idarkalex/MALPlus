using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Widget;
using MALPlus.Services;
using MALPlus.XShared.BL;

namespace MALPlus.Platforms.Android.Widgets;

[Service(Permission = "android.permission.BIND_REMOTEVIEWS", Exported = false)]
public sealed class CalendarWidgetRemoteViewsService : RemoteViewsService
{
    public override IRemoteViewsFactory OnGetViewFactory(Intent intent)
    {
        return new CalendarWidgetRemoteViewsFactory(ApplicationContext);
    }
}

internal sealed class CalendarWidgetRemoteViewsFactory : Java.Lang.Object, RemoteViewsService.IRemoteViewsFactory
{
    private readonly Context _context;
    private List<WidgetAiringItem> _items = new();

    public CalendarWidgetRemoteViewsFactory(Context context)
    {
        _context = context;
    }

    public int Count => _items.Count;
    public bool HasStableIds => true;
    public RemoteViews LoadingView => null;
    public int ViewTypeCount => 1;

    public void OnCreate()
    {
        LoadSnapshot();
    }

    public void OnDataSetChanged()
    {
        LoadSnapshot();
    }

    public void OnDestroy()
    {
        _items.Clear();
    }

    public long GetItemId(int position)
    {
        if (position >= 0 && position < _items.Count)
            return _items[position].MalId;
        return position;
    }

    public RemoteViews GetViewAt(int position)
    {
        if (position < 0 || position >= _items.Count)
            return null;

        var item = _items[position];
        var rv = new RemoteViews(_context.PackageName, Resource.Layout.widget_calendar_item);

        rv.SetTextViewText(Resource.Id.widget_item_day, item.DayLabel ?? string.Empty);
        rv.SetTextViewText(Resource.Id.widget_item_time, item.TimeLabel ?? string.Empty);
        rv.SetTextViewText(Resource.Id.widget_item_title, item.Title ?? string.Empty);
        rv.SetTextViewText(Resource.Id.widget_item_ep, $"Episode {item.Episode}");

        var dayColor = item.IsToday
            ? global::Android.Graphics.Color.ParseColor("#7C9BFF")
            : global::Android.Graphics.Color.ParseColor("#9AA3B2");
        rv.SetTextColor(Resource.Id.widget_item_day, dayColor);

        var poster = WidgetPosterCache.GetOrDownloadBitmap(item.MalId, item.ImgUrl, allowNetwork: true);
        if (poster != null)
            rv.SetImageViewBitmap(Resource.Id.widget_item_poster, poster);
        else
            rv.SetImageViewResource(Resource.Id.widget_item_poster, Resource.Mipmap.ic_launcher_malplus);

        var fillIn = new Intent();
        fillIn.SetData(global::Android.Net.Uri.Parse($"malplus://animedetails?id={item.MalId}&manga=false"));
        rv.SetOnClickFillInIntent(Resource.Id.widget_item_root, fillIn);

        return rv;
    }

    private void LoadSnapshot()
    {
        try
        {
            var path = System.IO.Path.Combine(FileSystem.AppDataDirectory, NotificationCheckService.WidgetCacheFile);
            if (!File.Exists(path))
            {
                _items = new List<WidgetAiringItem>();
                return;
            }

            var json = File.ReadAllText(path);
            var snapshot = JsonSerializer.Deserialize<WidgetAiringSnapshot>(json);
            _items = snapshot?.Items ?? new List<WidgetAiringItem>();
        }
        catch (Exception ex)
        {
            AppLog.Warn("CalendarWidget", "LoadSnapshot failed: " + ex.Message);
            _items = new List<WidgetAiringItem>();
        }
    }
}
