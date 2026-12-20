using System;
using System.Threading.Tasks;
using Android.Content;
using AndroidX.Core.App;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;

namespace MALPlus;

[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class NotificationActionReceiver : BroadcastReceiver
{
    public const string ActionMarkWatched = "com.idarkalex.malplus.ACTION_MARK_WATCHED";
    public const string ExtraMalId = "mal_id";
    public const string ExtraNotifId = "notif_id";

    public override void OnReceive(Context context, Intent intent)
    {
        if (context == null || intent == null)
            return;

        if (!string.Equals(intent.Action, ActionMarkWatched, StringComparison.Ordinal))
            return;

        var malId = intent.GetIntExtra(ExtraMalId, 0);
        var notifId = intent.GetIntExtra(ExtraNotifId, 0);

        if (notifId != 0)
            NotificationManagerCompat.From(context).Cancel(notifId);

        if (malId <= 0)
            return;

        var pending = GoAsync();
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
                AppLog.Warn("NotifAction", "MarkWatched failed: " + ex.Message);
            }
            finally
            {
                pending?.Finish();
            }
        });
    }
}
