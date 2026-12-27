using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.ApplicationModel;

namespace MALPlus.Services;

/// <summary>
/// Lightweight minute-aligned clock that ticks visible airing countdowns
/// (e.g. "1D 45M" -> "1D 44M" -> "1D 43M") purely from cached NextAirUtc
/// timestamps and the local system clock. Zero network calls. Paused in OnSleep.
/// </summary>
public static class AirCountdownClock
{
    private static CancellationTokenSource _cts;
    private static readonly object Lock = new();

    /// <summary>Fired on the UI thread when at least one visible countdown text changed.</summary>
    public static event Action CountdownsChanged;

    public static void Start()
    {
        CancellationToken token;
        lock (Lock)
        {
            if (_cts != null && !_cts.IsCancellationRequested)
                return;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            token = _cts.Token;
        }

        _ = RunLoopAsync(token);
    }

    public static void Stop()
    {
        lock (Lock)
        {
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
            _cts = null;
        }
    }

    private static async Task RunLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                // Align to the next exact minute boundary (:00 seconds) + 250ms buffer
                // so the new minute is definitely active when we recalculate.
                var now = DateTime.UtcNow;
                var msUntilNextMinute = 60_000 - (now.Second * 1000 + now.Millisecond) + 250;
                if (msUntilNextMinute < 500)
                    msUntilNextMinute += 60_000;

                await Task.Delay(msUntilNextMinute, token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                    break;

                MainThread.BeginInvokeOnMainThread(RefreshNow);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                AppLog.Debug("AirCountdownClock", "Tick error: " + ex.Message);
            }
        }
    }

    public static void RefreshNow()
    {
        try
        {
            var listVm = ViewModelLocator.AnimeList;
            if (listVm == null)
                return;

            var anyChanged = false;
            var items = listVm.DisplayedItems?.ToList();
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (item != null && item.RefreshCountdownFromClock())
                        anyChanged = true;
                }
            }

            if (anyChanged)
                CountdownsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Debug("AirCountdownClock", "RefreshNow failed: " + ex.Message);
        }
    }
}
