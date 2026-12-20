using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MALPlus.Adapters;

namespace MALPlus.Services;

public sealed class MauiCalendarExportProvider : ICalendarExportProvider
{
    public async Task<bool> ExportToCalendarAsync(CalendarExportEvent evt)
    {
        if (evt == null)
            return false;

#if ANDROID
        try
        {
            var activity = Platform.CurrentActivity ?? Android.App.Application.Context;
            var startMs = new DateTimeOffset(evt.StartUtc.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
            var endUtc = evt.EndUtc > evt.StartUtc ? evt.EndUtc : evt.StartUtc.AddMinutes(25);
            var endMs = new DateTimeOffset(endUtc.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();

            var intent = new Android.Content.Intent(Android.Content.Intent.ActionInsert)
                .SetData(Android.Provider.CalendarContract.Events.ContentUri)
                .PutExtra(Android.Provider.CalendarContract.ExtraEventBeginTime, startMs)
                .PutExtra(Android.Provider.CalendarContract.ExtraEventEndTime, endMs)
                .PutExtra(Android.Provider.CalendarContract.Events.InterfaceConsts.Title, evt.Title ?? "Anime Episode")
                .PutExtra(Android.Provider.CalendarContract.Events.InterfaceConsts.Description, evt.Description ?? string.Empty);

            if (evt.IsWeekly)
                intent.PutExtra(Android.Provider.CalendarContract.Events.InterfaceConsts.Rrule, "FREQ=WEEKLY");

            if (activity is not Android.App.Activity)
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);

            await MainThread.InvokeOnMainThreadAsync(() => activity.StartActivity(intent));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("CalendarExport", "Android Calendar intent failed: " + ex.Message);
        }
#endif
        try
        {
            var startUtc = evt.StartUtc.ToUniversalTime();
            var endUtc = (evt.EndUtc > evt.StartUtc ? evt.EndUtc : evt.StartUtc.AddMinutes(25)).ToUniversalTime();

            var sb = new StringBuilder();
            sb.AppendLine("BEGIN:VCALENDAR");
            sb.AppendLine("VERSION:2.0");
            sb.AppendLine("PRODID:-//MALPlus//Anime Calendar//EN");
            sb.AppendLine("BEGIN:VEVENT");
            sb.AppendLine($"UID:malplus-{evt.MalId}-{startUtc:yyyyMMddTHHmmssZ}@malplus");
            sb.AppendLine($"DTSTAMP:{DateTime.UtcNow:yyyyMMddTHHmmssZ}");
            sb.AppendLine($"DTSTART:{startUtc:yyyyMMddTHHmmssZ}");
            sb.AppendLine($"DTEND:{endUtc:yyyyMMddTHHmmssZ}");
            if (evt.IsWeekly)
                sb.AppendLine("RRULE:FREQ=WEEKLY");
            sb.AppendLine($"SUMMARY:{EscapeIcs(evt.Title ?? "Anime Episode")}");
            if (!string.IsNullOrWhiteSpace(evt.Description))
                sb.AppendLine($"DESCRIPTION:{EscapeIcs(evt.Description)}");
            sb.AppendLine("END:VEVENT");
            sb.AppendLine("END:VCALENDAR");

            var path = Path.Combine(FileSystem.CacheDirectory, $"malplus_airing_{evt.MalId}.ics");
            await File.WriteAllTextAsync(path, sb.ToString()).ConfigureAwait(false);

            return await MainThread.InvokeOnMainThreadAsync(async () =>
                await Launcher.Default.OpenAsync(new OpenFileRequest
                {
                    Title = evt.Title ?? "Export to Calendar",
                    File = new ReadOnlyFile(path)
                }));
        }
        catch (Exception ex)
        {
            AppLog.Warn("CalendarExport", "ICS export failed: " + ex.Message);
            return false;
        }
    }

    private static string EscapeIcs(string value)
    {
        return (value ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n");
    }
}
