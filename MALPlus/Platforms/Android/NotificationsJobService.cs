using System;
using System.Threading.Tasks;
using Android.App;
using Android.App.Job;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus;

[Service(Name = "com.idarkalex.malplus.NotificationsJobService",
         Permission = "android.permission.BIND_JOB_SERVICE",
         Exported = true)]
public sealed class NotificationsJobService : JobService
{
    public override bool OnStartJob(JobParameters @params)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (!AppServices.IsBuilt)
                    MauiViewModelLocator.RegisterDependencies();

                if (!Credentials.Authenticated)
                {
                    Credentials.Init();
                    await Credentials.TryRestoreSessionAsync().ConfigureAwait(false);
                    if (Credentials.Authenticated)
                        Credentials.TryRestoreWebSession();
                }

                var mgr = ResourceLocator.NotificationsTaskManager;
                if (mgr != null)
                {
                    var forceAiring = false;
                    try
                    {
                        var lastMan = ResourceLocator.ApplicationDataService["AiringMandatoryLastRefresh"] as string;
                        if (string.IsNullOrEmpty(lastMan) ||
                            !DateTime.TryParse(lastMan, out var parsed) ||
                            DateTime.UtcNow - parsed > TimeSpan.FromMinutes(30))
                        {
                            forceAiring = true;
                        }
                    }
                    catch { forceAiring = true; }

                    await mgr.RunNotificationsCheckNowAsync(forceAiring).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("NotificationsJob", "Background job failed: " + ex.Message);
            }
            finally
            {
                JobFinished(@params, false);
            }
        });
        return true;
    }

    public override bool OnStopJob(JobParameters @params)
    {
        return true;
    }
}
