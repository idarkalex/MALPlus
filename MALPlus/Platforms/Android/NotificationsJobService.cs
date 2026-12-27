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
    private System.Threading.CancellationTokenSource _jobCts;

    public override bool OnStartJob(JobParameters @params)
    {
        var cts = new System.Threading.CancellationTokenSource();
        var prev = System.Threading.Interlocked.Exchange(ref _jobCts, cts);
        if (prev != null)
        {
            try { prev.Cancel(); } catch { }
            prev.Dispose();
        }
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                if (token.IsCancellationRequested)
                    return;

                if (!AppServices.IsBuilt)
                    MauiViewModelLocator.RegisterDependencies();

                if (!Credentials.Authenticated)
                {
                    Credentials.Init();
                    await Credentials.TryRestoreSessionAsync().ConfigureAwait(false);
                    if (Credentials.Authenticated)
                        Credentials.TryRestoreWebSession();
                }

                if (token.IsCancellationRequested)
                    return;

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
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppLog.Warn("NotificationsJob", "Background job failed: " + ex.Message);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    JobFinished(@params, false);
            }
        }, token);
        return true;
    }

    public override bool OnStopJob(JobParameters @params)
    {
        var cts = System.Threading.Interlocked.Exchange(ref _jobCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
        return true;
    }
}
