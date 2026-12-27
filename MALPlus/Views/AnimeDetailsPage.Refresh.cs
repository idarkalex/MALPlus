using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage : IPullToRefreshHost
{
    public PullToRefreshIndicator PullRefreshHost => PullRefresh;

    private void AttachPullToRefresh()
    {
        PullRefresh?.Attach(
            scrollView: PageScroll,
            refreshAsync: async () =>
            {
                AppLog.Warn("AnimeDetails", "MALPLUS pull-to-refresh triggered");
                if (Vm != null)
                    await Vm.RefreshEssentialsAsync();
            },
            topInsetProvider: GetTopInsetDp,
            maxStartYProvider: () => (HeroVisualHeight + 8) * Math.Max(0.5, _pageVisualScale),
            canStartProvider: () =>
                _isAppearing &&
                DetailsSheet?.IsOpen != true &&
                !(VideoOverlay?.IsVisible ?? false) &&
                _imageViewer?.IsOpen != true);
    }
}
