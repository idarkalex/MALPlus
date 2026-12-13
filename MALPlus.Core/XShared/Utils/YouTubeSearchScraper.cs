using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MALPlus.XShared.Utils
{
    /// <summary>
    ///     Picks a YouTube search result whose title actually matches the query.
    ///     The old scrape took the first <c>"videoId"</c> in the page, which for
    ///     long-tail queries (full movie titles and the like) is routinely a
    ///     trailer, a clip or an unrelated upload, so playback opened on random
    ///     videos. Candidates are now scored by how many query tokens their
    ///     title contains and only a passable match is returned; callers fall
    ///     back to opening the search-results page when nothing qualifies.
    /// </summary>
    public static partial class YouTubeSearchScraper
    {
        public static List<(string VideoId, string Title)> ExtractCandidates(string html)
        {
            var results = new List<(string, string)>();
            if (string.IsNullOrEmpty(html))
                return results;

            var seen = new HashSet<string>();
            var matches = VideoIdRegex().Matches(html);
            for (var i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                var id = match.Groups[1].Value;
                if (!seen.Add(id))
                    continue;

                var windowEnd = i + 1 < matches.Count ? matches[i + 1].Index : html.Length;
                var windowLength = Math.Min(windowEnd - match.Index, 2500);
                var window = html.Substring(match.Index, windowLength);
                var titleMatch = TitleRegex().Match(window);
                var title = titleMatch.Success ? DecodeJsonString(titleMatch.Groups[1].Value) : string.Empty;
                results.Add((id, title));
            }
            return results;
        }

        public static string ExtractVerifiedVideoId(string html, string query, double minOverlap = 0.6)
        {
            var candidates = ExtractCandidates(html);
            if (candidates.Count == 0)
                return null;

            var tokens = QueryTokens(query);
            if (tokens.Count == 0)
                return candidates[0].VideoId;

            foreach (var (videoId, title) in candidates)
            {
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                var normalized = Normalize(title);
                var hits = tokens.Count(t => normalized.Contains(t));
                if ((double)hits / tokens.Count >= minOverlap)
                    return videoId;
            }
            return null;
        }

        private static List<string> QueryTokens(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return new List<string>();
            return WordTokenRegex().Matches(query)
                .Cast<Match>()
                .Select(m => m.Value.ToLowerInvariant())
                .Where(t => t.Length >= 3 && t != "op" && t != "ed")
                .Distinct()
                .ToList();
        }

        private static string Normalize(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
                else
                    sb.Append(' ');
            }
            return sb.ToString();
        }

        private static string DecodeJsonString(string raw)
        {
            var decoded = UnicodeEscapeRegex().Replace(raw, m =>
                ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            return decoded.Replace("\\\"", "\"").Replace("\\\\", "\\").Trim();
        }

        [GeneratedRegex("\"videoId\":\"([A-Za-z0-9_\\-]{11})\"")]
        private static partial Regex VideoIdRegex();

        [GeneratedRegex("\"title\":\\{\"runs\":\\[\\{\"text\":\"((?:[^\"\\\\]|\\\\.)*)\"")]
        private static partial Regex TitleRegex();

        [GeneratedRegex("[A-Za-z0-9]{2,}")]
        private static partial Regex WordTokenRegex();

        [GeneratedRegex("\\\\u([0-9a-fA-F]{4})")]
        private static partial Regex UnicodeEscapeRegex();
    }
}
