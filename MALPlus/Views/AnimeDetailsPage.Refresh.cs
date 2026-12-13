using System;
using System.Threading.Tasks;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    // Pull-to-refresh: essentials first (details + loaded cast/staff), the
    // long-tail sections refresh in the background (RefreshEssentialsAsync).
    // The indicator is taken down in finally rather than bound: a TwoWay
    // IsRefreshing binding to a VM flag that the reload itself guards on
    // deadlocks the gesture (the forum pull-to-refresh bug).
    private async void OnDetailsRefreshing(object sender, EventArgs e)
    {
        AppLog.Warn("AnimeDetails", "MALPLUS pull-to-refresh triggered");
        try
        {
            if (Vm != null)
                await Vm.RefreshEssentialsAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS pull-to-refresh failed: " + ex.Message);
        }
        finally
        {
            DetailsRefresh.IsRefreshing = false;
        }
    }
}
