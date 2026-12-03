#if DEBUG
using Android.Content;
using MALPlus.Services;

namespace MALPlus.Platforms.Android;

[BroadcastReceiver(Enabled = true, Exported = true, Name = "com.idarkalex.malplus.DebugSmokeReceiver")]
[global::Android.App.IntentFilter(new[] { "com.idarkalex.malplus.SMOKE_CMD" })]
public sealed class DebugSmokeReceiver : BroadcastReceiver
{
    public override void OnReceive(Context context, Intent intent)
    {
        if (intent == null)
            return;

        var cmd = intent.GetStringExtra("cmd");
        var arg = intent.GetStringExtra("arg") ?? string.Empty;
        var seq = intent.GetStringExtra("seq") ?? "0";
        if (string.IsNullOrWhiteSpace(cmd))
            return;

        DebugSmokeRunner.Execute(cmd, arg, seq);
    }
}
#endif
