using System;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MALPlus.Services;

/// <summary>
///     Watches the UI thread for stalls and leaves a breadcrumb when one happens.
/// </summary>
/// <remarks>
///     <para>
///     The ANR reports only showed the main thread parked inside the runtime with no managed stack
///     (the shipped build is not debuggable), so there was no way to tell a GC pause from a lock
///     from a long computation. A repeating dispatcher timer runs on the UI thread, which means the
///     gap between two ticks IS the stall: while the thread is busy or blocked, no tick is queued.
///     </para>
///     <para>
///     The breadcrumb carries the collection counts on purpose. A stall that lines up with a gen2
///     collection is memory pressure; one that does not is work or a lock, and the phase says which
///     part of the page was running at the time.
///     </para>
/// </remarks>
public static class UiWatchdog
{
    private const int TickIntervalMs = 250;
    private const int StallThresholdMs = 600;

    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static long _lastTickMs;
    private static bool _started;
    private static string _phase = "startup";

    public static void Start()
    {
        if (_started)
            return;
        _started = true;
        _lastTickMs = Clock.ElapsedMilliseconds;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                var timer = Application.Current?.Dispatcher?.CreateTimer();
                if (timer == null)
                    return;

                timer.Interval = TimeSpan.FromMilliseconds(TickIntervalMs);
                timer.IsRepeating = true;
                timer.Tick += (_, __) =>
                {
                    var now = Clock.ElapsedMilliseconds;
                    var gap = now - _lastTickMs;
                    _lastTickMs = now;
                    if (gap < StallThresholdMs)
                        return;

                    AppLog.Warn("Watchdog",
                        $"[Lag] UI thread stalled {gap}ms phase={_phase} " +
                        $"heap={GC.GetTotalMemory(false) / 1048576}MB " +
                        $"gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)}");
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                AppLog.Warn("Watchdog", "Timer start failed: " + ex.GetType().Name);
            }
        });
    }

    /// <summary>
    ///     Names what the page is doing, so a stall can be attributed. Cheap by design: called from
    ///     hot paths such as scroll and chunk appends, so it only swaps a field.
    /// </summary>
    public static void Phase(string phase)
    {
        _phase = phase;
    }
}
