using System.Collections.Generic;
using System.Threading.Tasks;
using MALPlus.Models.Enums;

namespace MALPlus.Adapters
{
    public sealed class NotificationAlert
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public string DeepLink { get; set; }
        public string ImageUrl { get; set; }
        public MalNotificationsTypes Type { get; set; }
        public int MalId { get; set; }
        public int Episode { get; set; }
    }

    public interface INotificationsTaskManager
    {
        void StartNotificationsTask();
        void StopNotificationsTask();
        void UpdateNotificationsSchedule();
        Task<int> RunNotificationsCheckNowAsync(bool forceAiringCheck = false);
        Task<bool> EnsureNotificationPermissionAsync();
        void ShowAlerts(IReadOnlyList<NotificationAlert> alerts);
    }
}
