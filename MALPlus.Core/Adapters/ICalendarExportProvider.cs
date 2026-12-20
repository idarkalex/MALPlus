using System;
using System.Threading.Tasks;

namespace MALPlus.Adapters
{
    public sealed class CalendarExportEvent
    {
        public int MalId { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public bool IsWeekly { get; set; }
    }

    public interface ICalendarExportProvider
    {
        Task<bool> ExportToCalendarAsync(CalendarExportEvent evt);
    }
}
