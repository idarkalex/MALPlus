using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.ApiResponses;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.Models.Models.Notifications;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.MagicalRawQueries
{
    public static class MalNotificationsQuery
    {
        public static async Task<List<MalNotification>> GetNotifications()
        {
            try
            {
                var client = await ResourceLocator.MalHttpContextProvider.GetHttpContextAsync();

                var response =
                    await client.GetAsync("https://myanimelist.net/notification");


                var doc = await response.Content.ReadAsStringAsync();
                var output = new List<MalNotification>();
                try
                {
                    var scriptBeginPos = doc.IndexOf("\nwindow.MAL.notification",StringComparison.CurrentCultureIgnoreCase);
                    if (scriptBeginPos == -1)
                        return output;
                    var scriptBegin = doc.Substring(scriptBeginPos);
                    var startPos = scriptBegin.IndexOf('=');
                    if (startPos < 0)
                        return output;
                    var jsonStart = scriptBegin.IndexOf('{', startPos + 1);
                    if (jsonStart < 0)
                        return output;
                    var jsonEnd = FindMatchingBrace(scriptBegin, jsonStart);
                    if (jsonEnd < 0)
                        return output;
                    var json = scriptBegin.Substring(jsonStart, jsonEnd - jsonStart + 1);
                    var notifications =
                        JsonSerializer.Deserialize<MalScrappedRootNotification>(json, AppJson.Options);

                    foreach (var notification in notifications.items)
                    {
                        if(notification.typeIdentifier == "on_air" && (notification.animes == null || !notification.animes.Any()))
                            continue;
                        output.Add(new MalNotification(notification));
                    }
                }
                catch (Exception)
                {
                    //hatml
                }

                return output;
            }
            catch (Exception)
            {
                //inner background task exception ¯\_(ツ)_/¯
                return new List<MalNotification>();
            }

        }

        public static Task<bool> MarkNotifiactionsAsRead(MalNotification notification)
        {
            return MarkNotifiactionsAsRead(new[] {notification});
        }

        public static async Task<bool> MarkNotifiactionsAsRead(IEnumerable<MalNotification> notification)
        {
            try
            {
                var client = await ResourceLocator.MalHttpContextProvider.GetHttpContextAsync();

                var dto = new ReadNotificationDTO(notification, client.Token);
                using var content = new StringContent(JsonSerializer.Serialize(dto, AppJson.Options), System.Text.Encoding.UTF8, "application/json");
                using var response = await client.PostAsync("https://myanimelist.net/notification/api/check-items-as-read.json", content);

                return (await response.Content.ReadAsStringAsync()).Contains("true");

            }
            catch (Exception)
            {
                ResourceLocator.MalHttpContextProvider.ErrorMessage("Notifications");
                return false;
            }
        }


        private static int FindMatchingBrace(string text, int openIndex)
        {
            var depth = 0;
            var inString = false;
            var escaped = false;
            for (var i = openIndex; i < text.Length; i++)
            {
                var ch = text[i];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (ch == '"')
                    inString = true;
                else if (ch == '{')
                    depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }
            return -1;
        }

        private class ReadNotificationDTO
        {
            public ReadNotificationDTO(IEnumerable<MalNotification> notifications,string token)
            {
                csrf_token = token;
                notification_ids = notifications.Select(notification => notification.Id).ToList();
            }

            public string csrf_token { get; private set; }
            public List<string> notification_ids { get; private set; }
        }
    }
}
