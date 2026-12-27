#if ANDROID
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Rect = global::Android.Graphics.Rect;
using AndroidX.RecyclerView.Widget;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Platforms.Android.Cards;

internal sealed class NativePosterViewHolder : RecyclerView.ViewHolder
{
    public NativePosterCardView PosterView { get; }
    public NativeDetailedListCardView DetailedView { get; }

    public NativePosterViewHolder(NativePosterCardView view) : base(view) => PosterView = view;
    public NativePosterViewHolder(NativeDetailedListCardView view) : base(view) => DetailedView = view;
}

/// <summary>
///     Zero-MAUI-overhead RecyclerView.Adapter powering AnimePosterGrid on Android.
///     ViewType 0 = NativePosterCardView (grid), ViewType 1 = NativeDetailedListCardView (list).
/// </summary>
internal sealed class NativePosterRecyclerAdapter : RecyclerView.Adapter
{
    public const int ViewTypeGrid = 0;
    public const int ViewTypeDetailed = 1;

    private readonly Action<object> _onTap;
    private readonly Action<object> _onLongPress;
    private readonly Action _onStyleChanged;
    private IList _items;
    private List<object> _snapshot;
    private INotifyCollectionChanged _notifier;

    private bool _detailedMode;
    private bool _showEntryIndicators;
    private bool _quickStepEnabled = true;
    private bool _centerTitle;
    private int _cellWidthPx;
    private int _cellHeightPx;

    public NativePosterRecyclerAdapter(
        Action<object> onTap,
        Action<object> onLongPress,
        Action onStyleChanged)
    {
        _onTap = onTap;
        _onLongPress = onLongPress;
        _onStyleChanged = onStyleChanged;
        SubscribeSettings();
    }

    private void SubscribeSettings()
    {
        ThemeService.ThemeChanged -= HandleStyleSettingChanged;
        ThemeService.ThemeChanged += HandleStyleSettingChanged;
        Settings.RoundedPostersChanged -= HandleStyleSettingChanged;
        Settings.RoundedPostersChanged += HandleStyleSettingChanged;
        Settings.PosterTitleBelowChanged -= HandleStyleSettingChanged;
        Settings.PosterTitleBelowChanged += HandleStyleSettingChanged;
        Settings.PosterQuickStepModeChanged -= HandleStyleSettingChanged;
        Settings.PosterQuickStepModeChanged += HandleStyleSettingChanged;
        Settings.ShowPosterProgressBarChanged -= HandleStyleSettingChanged;
        Settings.ShowPosterProgressBarChanged += HandleStyleSettingChanged;
    }

    public void EnsureSubscribed() => SubscribeSettings();

    public void UnsubscribeSettings()
    {
        ThemeService.ThemeChanged -= HandleStyleSettingChanged;
        Settings.RoundedPostersChanged -= HandleStyleSettingChanged;
        Settings.PosterTitleBelowChanged -= HandleStyleSettingChanged;
        Settings.PosterQuickStepModeChanged -= HandleStyleSettingChanged;
        Settings.ShowPosterProgressBarChanged -= HandleStyleSettingChanged;
        DetachNotifier();
    }

    private void HandleStyleSettingChanged()
    {
        Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(() =>
        {
            NativePosterDrawHelper.RefreshThemeColors();
            _onStyleChanged?.Invoke();
        });
    }

    public void SetOptions(bool detailedMode, bool showEntryIndicators, bool quickStepEnabled, bool centerTitle, int cellWidthPx, int cellHeightPx)
    {
        bool changed = _detailedMode != detailedMode ||
                       _showEntryIndicators != showEntryIndicators ||
                       _quickStepEnabled != quickStepEnabled ||
                       _centerTitle != centerTitle ||
                       _cellWidthPx != cellWidthPx ||
                       _cellHeightPx != cellHeightPx;

        _detailedMode = detailedMode;
        _showEntryIndicators = showEntryIndicators;
        _quickStepEnabled = quickStepEnabled;
        _centerTitle = centerTitle;
        _cellWidthPx = cellWidthPx;
        _cellHeightPx = cellHeightPx;

        if (changed)
            NotifyDataSetChanged();
    }

    public void SetSource(IEnumerable source)
    {
        if (ReferenceEquals(_notifier, source))
            return;
        DetachNotifier();

        if (source is INotifyCollectionChanged ncc)
        {
            _notifier = ncc;
            _notifier.CollectionChanged += OnCollectionChanged;
        }

        if (source is IList list)
        {
            _items = list;
            _snapshot = null;
        }
        else if (source != null)
        {
            _items = null;
            _snapshot = new List<object>();
            foreach (var obj in source)
                _snapshot.Add(obj);
        }
        else
        {
            _items = null;
            _snapshot = null;
        }

        NotifyDataSetChanged();
    }

    private void DetachNotifier()
    {
        if (_notifier != null)
        {
            _notifier.CollectionChanged -= OnCollectionChanged;
            _notifier = null;
        }
    }

    private void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        void Apply()
        {
            try
            {
                switch (e.Action)
                {
                    case NotifyCollectionChangedAction.Add when e.NewItems != null && e.NewStartingIndex >= 0:
                        NotifyItemRangeInserted(e.NewStartingIndex, e.NewItems.Count);
                        break;
                    case NotifyCollectionChangedAction.Remove when e.OldItems != null && e.OldStartingIndex >= 0:
                        NotifyItemRangeRemoved(e.OldStartingIndex, e.OldItems.Count);
                        break;
                    case NotifyCollectionChangedAction.Replace when e.NewItems != null && e.NewStartingIndex >= 0:
                        NotifyItemRangeChanged(e.NewStartingIndex, e.NewItems.Count);
                        break;
                    default:
                        NotifyDataSetChanged();
                        break;
                }
            }
            catch
            {
                NotifyDataSetChanged();
            }
        }

        if (Microsoft.Maui.ApplicationModel.MainThread.IsMainThread)
            Apply();
        else
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(Apply);
    }

    public override int ItemCount => _items?.Count ?? _snapshot?.Count ?? 0;

    public object GetItem(int position)
    {
        if (position < 0)
            return null;
        if (_items != null && position < _items.Count)
            return _items[position];
        if (_snapshot != null && position < _snapshot.Count)
            return _snapshot[position];
        return null;
    }

    public override int GetItemViewType(int position) => _detailedMode ? ViewTypeDetailed : ViewTypeGrid;

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        var context = parent.Context;
        if (viewType == ViewTypeDetailed)
        {
            var view = new NativeDetailedListCardView(context, _onTap, _onLongPress)
            {
                LayoutParameters = new RecyclerView.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    (int)Math.Round(154f * (context.Resources?.DisplayMetrics?.Density ?? 1f)))
            };
            return new NativePosterViewHolder(view);
        }

        var poster = new NativePosterCardView(context, _onTap, _onLongPress)
        {
            LayoutParameters = new RecyclerView.LayoutParams(
                _cellWidthPx > 0 ? _cellWidthPx : ViewGroup.LayoutParams.MatchParent,
                _cellHeightPx > 0 ? _cellHeightPx : ViewGroup.LayoutParams.WrapContent)
        };
        return new NativePosterViewHolder(poster);
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (holder is not NativePosterViewHolder nvh)
            return;
        var vm = GetItem(position) as AnimeItemViewModel;

        if (nvh.DetailedView != null)
        {
            var lp = nvh.DetailedView.LayoutParameters;
            int targetH = nvh.DetailedView.DesiredHeightPx;
            if (lp != null && lp.Height != targetH)
            {
                lp.Height = targetH;
                nvh.DetailedView.LayoutParameters = lp;
            }
            nvh.DetailedView.Bind(vm);
            return;
        }

        if (nvh.PosterView != null)
        {
            var lp = nvh.PosterView.LayoutParameters;
            if (lp != null && _cellWidthPx > 0 && _cellHeightPx > 0 &&
                (lp.Width != _cellWidthPx || lp.Height != _cellHeightPx))
            {
                lp.Width = _cellWidthPx;
                lp.Height = _cellHeightPx;
                nvh.PosterView.LayoutParameters = lp;
            }
            nvh.PosterView.Bind(vm, _showEntryIndicators, _quickStepEnabled, _centerTitle);
        }
    }

    public override void OnViewRecycled(Java.Lang.Object holder)
    {
        base.OnViewRecycled(holder);
        if (holder is NativePosterViewHolder nvh)
        {
            nvh.PosterView?.Unbind();
            nvh.DetailedView?.Unbind();
        }
    }
}

internal sealed class NativeGridSpacingDecoration : RecyclerView.ItemDecoration
{
    public int Span { get; set; } = 3;
    public int GapPx { get; set; }

    public override void GetItemOffsets(Rect outRect, global::Android.Views.View view, RecyclerView parent, RecyclerView.State state)
    {
        if (Span <= 0 || GapPx <= 0)
        {
            outRect.Set(0, 0, 0, 0);
            return;
        }

        int pos = parent.GetChildAdapterPosition(view);
        if (pos < 0)
        {
            outRect.Set(0, 0, 0, 0);
            return;
        }

        int col = pos % Span;
        outRect.Left = col * GapPx / Span;
        outRect.Right = GapPx - (col + 1) * GapPx / Span;
        outRect.Top = pos >= Span ? GapPx : 0;
        outRect.Bottom = 0;
    }
}

/// <summary>
///     Horizontal RecyclerView adapter for Discover home rails using NativePosterCardView.
/// </summary>
internal sealed class NativeHorizontalRailAdapter : RecyclerView.Adapter
{
    private readonly Action<object> _onTap;
    private readonly Action<object> _onLongPress;
    private readonly Func<object, PosterCardData> _binder;
    private readonly Func<object, AnimeItemViewModel> _vmGetter;
    private IList _items;
    private int _cardWidthPx;
    private int _cardHeightPx;

    public NativeHorizontalRailAdapter(
        Func<object, PosterCardData> binder,
        Func<object, AnimeItemViewModel> vmGetter,
        Action<object> onTap,
        Action<object> onLongPress)
    {
        _binder = binder;
        _vmGetter = vmGetter;
        _onTap = onTap;
        _onLongPress = onLongPress;
    }

    public void Update(IList items, int cardWidthPx, int cardHeightPx)
    {
        var sizeChanged = _cardWidthPx != cardWidthPx || _cardHeightPx != cardHeightPx;
        var prev = _items;
        _items = items;
        _cardWidthPx = cardWidthPx;
        _cardHeightPx = cardHeightPx;

        if (sizeChanged || prev == null || items == null || prev.Count == 0 || items.Count == 0)
        {
            NotifyDataSetChanged();
            return;
        }

        // Incremental update when list shape matches (avoids full rail flicker on airing/badge refresh).
        if (prev.Count == items.Count)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!ReferenceEquals(prev[i], items[i]))
                    NotifyItemChanged(i);
            }
            return;
        }

        NotifyDataSetChanged();
    }

    public override int ItemCount => _items?.Count ?? 0;

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        var view = new NativePosterCardView(parent.Context, _onTap, _onLongPress)
        {
            LayoutParameters = new RecyclerView.LayoutParams(
                _cardWidthPx > 0 ? _cardWidthPx : ViewGroup.LayoutParams.WrapContent,
                _cardHeightPx > 0 ? _cardHeightPx : ViewGroup.LayoutParams.MatchParent)
        };
        return new NativePosterViewHolder(view);
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (holder is not NativePosterViewHolder nvh || nvh.PosterView == null || _items == null || position < 0 || position >= _items.Count)
            return;
        var item = _items[position];
        var lp = nvh.PosterView.LayoutParameters;
        if (lp != null && _cardWidthPx > 0 && _cardHeightPx > 0 &&
            (lp.Width != _cardWidthPx || lp.Height != _cardHeightPx))
        {
            lp.Width = _cardWidthPx;
            lp.Height = _cardHeightPx;
            nvh.PosterView.LayoutParameters = lp;
        }
        nvh.PosterView.BindCustom(_binder(item), _vmGetter(item), _binder);
    }

    public override void OnViewRecycled(Java.Lang.Object holder)
    {
        base.OnViewRecycled(holder);
        if (holder is NativePosterViewHolder nvh)
            nvh.PosterView?.Unbind();
    }
}

internal sealed class NativeHorizontalSpacingDecoration : RecyclerView.ItemDecoration
{
    public int SpacingPx { get; set; }

    public override void GetItemOffsets(Rect outRect, global::Android.Views.View view, RecyclerView parent, RecyclerView.State state)
    {
        int pos = parent.GetChildAdapterPosition(view);
        outRect.Left = pos > 0 ? SpacingPx : 0;
        outRect.Right = 0;
        outRect.Top = 0;
        outRect.Bottom = 0;
    }
}
#endif
