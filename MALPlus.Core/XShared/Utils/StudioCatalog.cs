using System;
using System.Collections.Generic;
using System.Linq;
using MALPlus.Models.Enums;

namespace MALPlus.XShared.Utils
{
    public sealed class StudioCatalogEntry
    {
        public AnimeStudios Studio { get; }
        public int MalId { get; }
        public string Name { get; }

        public StudioCatalogEntry(AnimeStudios studio, int malId, string name)
        {
            Studio = studio;
            MalId = malId;
            Name = name;
        }
    }

    /// <summary>
    /// Cached in-memory index of all <see cref="AnimeStudios" /> entries so both the Studios
    /// picker and global search filter instantaneously without repeated enum reflection.
    /// </summary>
    public static class StudioCatalog
    {
        private static readonly Lazy<IReadOnlyList<StudioCatalogEntry>> CachedEntries = new(BuildEntries);

        private static IReadOnlyList<StudioCatalogEntry> BuildEntries()
        {
            return Enum.GetValues(typeof(AnimeStudios))
                .Cast<AnimeStudios>()
                .Select(s => new StudioCatalogEntry(
                    s,
                    Convert.ToInt32(s),
                    ((Enum)s).GetDescription() ?? s.ToString()))
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static IReadOnlyList<StudioCatalogEntry> GetAll() => CachedEntries.Value;

        /// <summary>
        /// Filters studios by <paramref name="query" /> ranking exact > prefix > substring matches.
        /// </summary>
        public static List<StudioCatalogEntry> Search(string query, int maxResults = int.MaxValue)
        {
            var all = CachedEntries.Value;
            if (string.IsNullOrWhiteSpace(query))
                return maxResults >= all.Count ? all.ToList() : all.Take(maxResults).ToList();

            var term = query.Trim();
            var exact = new List<StudioCatalogEntry>();
            var prefix = new List<StudioCatalogEntry>();
            var contains = new List<StudioCatalogEntry>();

            foreach (var entry in all)
            {
                if (string.Equals(entry.Name, term, StringComparison.OrdinalIgnoreCase))
                    exact.Add(entry);
                else if (entry.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                    prefix.Add(entry);
                else if (entry.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                    contains.Add(entry);
            }

            var results = new List<StudioCatalogEntry>(Math.Min(maxResults, exact.Count + prefix.Count + contains.Count));
            AppendUpTo(results, exact, maxResults);
            AppendUpTo(results, prefix, maxResults);
            AppendUpTo(results, contains, maxResults);
            return results;
        }

        private static void AppendUpTo(List<StudioCatalogEntry> dest, List<StudioCatalogEntry> source, int maxResults)
        {
            for (var i = 0; i < source.Count && dest.Count < maxResults; i++)
                dest.Add(source[i]);
        }
    }
}
