using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace MALPlus.XShared.Utils
{
    /// <summary>
    ///     Portable app backup: every Settings value (except anything token-
    ///     or password-shaped, so a shared backup cannot leak the session)
    ///     plus the locally marked/skipped episodes.
    /// </summary>
    public sealed class AppBackupData
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, JsonElement> Settings { get; set; } = new Dictionary<string, JsonElement>();
        public Dictionary<int, List<long>> SkippedEpisodes { get; set; } = new Dictionary<int, List<long>>();
    }

    public static class AppBackupService
    {
        private static bool IsSensitiveSetting(string propertyName)
            => propertyName.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0
               || propertyName.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0
               || propertyName.IndexOf("secret", StringComparison.OrdinalIgnoreCase) >= 0;

        public static string ExportToJson()
        {
            var data = new AppBackupData();

            foreach (var prop in typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                if (!prop.CanRead || IsSensitiveSetting(prop.Name))
                    continue;
                try
                {
                    var value = prop.GetValue(null);
                    if (value == null)
                        continue;
                    data.Settings[prop.Name] = JsonSerializer.SerializeToElement(value, value.GetType());
                }
                catch
                {
                    // A property whose getter needs UI/session state we do not
                    // have here simply is not part of the backup.
                }
            }

            try
            {
                data.SkippedEpisodes = DataCache.GetSkippedEpisodesSnapshot();
            }
            catch { }

            return JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        }

        public static bool TryImportFromJson(string json, out string error, out int appliedSettings)
        {
            error = null;
            appliedSettings = 0;
            AppBackupData data;
            try
            {
                data = JsonSerializer.Deserialize<AppBackupData>(json);
            }
            catch (Exception ex)
            {
                error = "Not a valid MAL+ backup file (" + ex.Message + ")";
                return false;
            }

            if (data == null || data.Version < 1)
            {
                error = "Not a valid MAL+ backup file.";
                return false;
            }

            if (data.Settings != null)
            {
                foreach (var kv in data.Settings)
                {
                    if (IsSensitiveSetting(kv.Key))
                        continue;
                    var prop = typeof(Settings).GetProperty(kv.Key, BindingFlags.Public | BindingFlags.Static);
                    if (prop == null || !prop.CanWrite)
                        continue;
                    try
                    {
                        var value = JsonSerializer.Deserialize(kv.Value.GetRawText(), prop.PropertyType);
                        prop.SetValue(null, value);
                        appliedSettings++;
                    }
                    catch
                    {
                        // Unknown or incompatible entry: skip it, keep the rest.
                    }
                }
            }

            if (data.SkippedEpisodes != null)
            {
                try
                {
                    DataCache.ReplaceSkippedEpisodes(data.SkippedEpisodes);
                }
                catch { }
            }

            return true;
        }
    }
}
