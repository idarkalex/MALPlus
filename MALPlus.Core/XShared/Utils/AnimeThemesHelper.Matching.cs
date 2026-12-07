using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MALPlus.XShared.Utils
{
    public static partial class AnimeThemesHelper
    {
        /// <summary>
        ///     Parses AnimeThemes' episode coverage into inclusive ranges.
        ///     The format is loose on purpose at their end and this has to survive all of it:
        ///     "1163", "1123-1138", "1157-1162, 1164-", "1-47, 1000". An open ended "1164-" means
        ///     "from 1164 onwards", which is capped generously because the field only exists to
        ///     decide whether two entries describe the same theme.
        /// </summary>
        internal static List<EpisodeRange> ParseEpisodeRanges(string raw)
        {
            var result = new List<EpisodeRange>();
            if (string.IsNullOrWhiteSpace(raw))
                return result;
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var token = part.Trim().Replace("–", "-").Replace("—", "-");
                if (token.Length == 0)
                    continue;
                var bounds = token.Split('-');
                if (!int.TryParse(bounds[0].Trim(), out var from))
                    continue;
                var to = from;
                if (bounds.Length > 1)
                {
                    var tail = bounds[1].Trim();
                    if (tail.Length == 0)
                        to = from + 5000;
                    else if (!int.TryParse(tail, out to))
                        continue;
                }
                if (to < from) { var swap = from; from = to; to = swap; }
                result.Add(new EpisodeRange(from, to));
            }
            return result;
        }

        /// <summary>
        ///     Parses the episode numbers out of a Tenrai theme line, e.g.
        ///     28: "Never Was Alone in This World (????????????)" by Maki Otsuki (eps 1163)
        ///     or a range such as "(eps 1139-)". The Japanese in those lines arrives as literal
        ///     question marks, which is why the title can never be the reliable key and this is.
        /// </summary>
        internal static List<EpisodeRange> ExtractEpisodeRanges(string opEdText)
        {
            var result = new List<EpisodeRange>();
            if (string.IsNullOrEmpty(opEdText))
                return result;
            var match = EpisodeRangeRegex().Match(opEdText);
            if (!match.Success)
                return result;
            if (!int.TryParse(match.Groups[1].Value, out var from))
                return result;
            var to = from;
            // The dash is captured separately: with "(eps 1139-)" the digits group does not
            // participate at all, so checking it alone made open ranges look like one episode.
            if (match.Groups[3].Success && int.TryParse(match.Groups[3].Value, out var parsedTail))
                to = parsedTail;
            else if (match.Groups[2].Success)
                to = from + 5000;
            if (to < from) { var swap = from; from = to; to = swap; }
            result.Add(new EpisodeRange(from, to));
            return result;
        }

        internal static bool RangesOverlap(List<EpisodeRange> a, List<EpisodeRange> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
                return false;
            foreach (var x in a)
            foreach (var y in b)
                if (x.From <= y.To && y.From <= x.To)
                    return true;
            return false;
        }

        private static string NormalizeSong(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            var sb = new System.Text.StringBuilder();
            foreach (var c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        ///     The shared way of reducing two names to something that can be compared.
        /// </summary>
        /// <remarks>
        ///     The same function the song matching has always used, offered for the season join so a
        ///     season of titles is matched with the rule the app already matches songs by rather than a
        ///     second scheme of its own. It keeps letters and digits and drops everything else, which
        ///     is why "Tensei Shitara Ken Deshita 2nd Season" survives as one key.
        /// </remarks>
        public static string NormalizeForMatch(string s) => NormalizeSong(s);

        /// <summary>
        /// Fuzzy score (0..1) of how much of the query words appear in the theme title.
        /// Extra words in the title never penalize, so a high but not perfect coincidence
        /// still matches (user requirement: no 100% needed).
        /// </summary>
        private static double SongMatchScore(string query, string songTitle)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(songTitle))
                return 0.0;
            var title = NormalizeSong(songTitle);
            if (title.Length == 0)
                return 0.0;
            var tokens = WordTokenRegex().Matches(query)
                .Cast<Match>()
                .Select(m => m.Value.ToLowerInvariant())
                .Distinct()
                .ToList();
            if (tokens.Count == 0)
                return 0.0;
            if (tokens.All(t => title.Contains(t)))
                return 1.0;
            return tokens.Count(t => title.Contains(t)) / (double)tokens.Count;
        }

        /// <summary>
        ///     Picks the theme for an OP/ED row.
        ///
        ///     Episode coverage is the primary key, and the reason is that the two sources name the
        ///     same theme in different languages. One Piece's last ending is
        ///     "Never Was Alone in This World" from Tenrai, with the Japanese mangled to literal
        ///     question marks, and AnimeThemes lists that exact episode as "Sekai wa Hitori ja
        ///     Nakatta". AnimeThemes has no alternate-title field, so there is nothing to translate
        ///     with and a fuzzy title score cannot rescue it: the row fell through to YouTube for
        ///     every Japanese-titled theme of a show whose list is entirely in English. Both sides
        ///     carry the episode numbers though, and they agree, so the join is done on those and
        ///     the title only breaks ties between candidates that overlap.
        ///
        ///     Sequence is still ignored on purpose: it is not aligned between the sources (Tenrai
        ///     calls "Sono Mirai" number 27 where AnimeThemes calls it 26).
        /// </summary>
        public static ThemeVideo FindMatch(List<ThemeVideo> videos, bool isOp, int sequence, string songQuery = null, string songName = null, string opEdText = null)
        {
            if (videos == null || videos.Count == 0)
                return null;

            // 1. Try preferred type first (OP for isOp=true, ED for isOp=false)
            var wantedType = isOp ? "OP" : "ED";
            var preferred = videos
                .Where(v => string.Equals(v.Type, wantedType, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var wanted = ExtractEpisodeRanges(opEdText);
            if (wanted.Count > 0 && preferred.Count > 0)
            {
                var overlapping = preferred.Where(v => RangesOverlap(wanted, v.Episodes)).ToList();
                if (overlapping.Count == 1)
                    return Lightest(overlapping[0], preferred);
                if (overlapping.Count > 1)
                {
                    // Several versions cover the same episodes. Score the title to choose between
                    // them, and fall back to the first rather than giving up when no title matches.
                    ThemeVideo bestByEpisode = null;
                    var bestEpisodeScore = 0.0;
                    foreach (var v in overlapping)
                    {
                        var score = ScoreSong(v, songQuery, songName);
                        if (score > bestEpisodeScore)
                        {
                            bestEpisodeScore = score;
                            bestByEpisode = v;
                        }
                    }
                    return Lightest(bestByEpisode ?? overlapping[0], overlapping);
                }
            }

            if (preferred.Count > 0)
            {
                ThemeVideo best = null;
                var bestScore = 0.0;
                foreach (var v in preferred)
                {
                    // Prefer the bare song name (artist tokens the title lacks would unfairly
                    // drag the score down); fall back to the full artist+song otherwise.
                    var score = ScoreSong(v, songQuery, songName);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = v;
                    }
                }
                if (bestScore >= 0.7)
                    return Lightest(best, preferred);
            }

            // 2. Fallback to opposite type (e.g. AnimeThemes classifies special episode OPs as EDs or vice-versa,
            // as in Gintama° where Saigo made II (ep 16) and Acchi Muite (ep 51) are listed as OPs on MAL but EDs in AnimeThemes).
            // Only accept a match if the title matches with high confidence (score >= 0.7).
            var other = videos
                .Where(v => !string.Equals(v.Type, wantedType, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (other.Count > 0)
            {
                ThemeVideo bestOther = null;
                var bestOtherScore = 0.0;
                foreach (var v in other)
                {
                    var score = ScoreSong(v, songQuery, songName);
                    if (score > bestOtherScore)
                    {
                        bestOtherScore = score;
                        bestOther = v;
                    }
                }
                if (bestOtherScore >= 0.7)
                    return Lightest(bestOther, other);
            }

            return null;
        }

        /// <summary>
        ///     Swaps the chosen encode for the smallest one that plays the same slot, keeping the winner
        ///     when the candidates are not interchangeable.
        /// </summary>
        /// <remarks>
        ///     AnimeThemes files one opening several times: One Piece's first exists as an NCDVD480 at
        ///     16.8 MB, a plain one at 30.4 and a v2 at 50.2. They are the same ninety seconds, so the
        ///     biggest is three times the transfer for nothing, and the order they arrive in is not
        ///     sorted by size, so "take the first" is how the 50 MB one got played.
        ///     <para>
        ///     Only applies inside the same theme slot, and never trades away the chosen song: a candidate
        ///     only replaces the winner when it is the same type and sequence, so a differently titled
        ///     version of the same episodes cannot slip in and defeat the match that just happened.
        ///     </para>
        /// </remarks>
        private static ThemeVideo Lightest(ThemeVideo chosen, List<ThemeVideo> candidates)
        {
            if (chosen == null || candidates == null || candidates.Count <= 1)
                return chosen;

            var matching = candidates.Where(v => v != null &&
                string.Equals(v.Type, chosen.Type, StringComparison.OrdinalIgnoreCase) &&
                v.Sequence == chosen.Sequence &&
                string.Equals(NormalizeSong(v.SongTitle), NormalizeSong(chosen.SongTitle), StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matching.Count <= 1)
                return chosen;

            // Mobile preference: 720p runs at full 24/30 FPS without dropping frames on software VP8 decoders.
            // 1080p software VP8 takes ~193ms/frame (~5 fps).
            var res720 = matching.Where(v => v.Resolution == 720).ToList();
            if (res720.Count > 0)
            {
                var minSize720 = res720.Where(v => v.Size > 0).OrderBy(v => v.Size).FirstOrDefault();
                return minSize720 ?? res720[0];
            }

            // If no 720p, look for other sub-1080 resolutions (e.g. 480p)
            var sub1080 = matching.Where(v => v.Resolution > 0 && v.Resolution < 1080).OrderByDescending(v => v.Resolution).ToList();
            if (sub1080.Count > 0)
            {
                var minSub = sub1080.Where(v => v.Size > 0).OrderBy(v => v.Size).FirstOrDefault();
                return minSub ?? sub1080[0];
            }

            // Otherwise pick the lightest overall
            var lightest = matching.Where(v => v.Size > 0).OrderBy(v => v.Size).FirstOrDefault();
            return lightest ?? chosen;
        }

        private static double ScoreSong(ThemeVideo v, string songQuery, string songName)
        {
            if (string.IsNullOrWhiteSpace(v?.SongTitle))
                return 0.0;
            return string.IsNullOrEmpty(songName)
                ? SongMatchScore(songQuery, v.SongTitle)
                : Math.Max(SongMatchScore(songName, v.SongTitle), SongMatchScore(songQuery, v.SongTitle));
        }

        public static int ParseSequence(string opEdText)
        {
            if (string.IsNullOrEmpty(opEdText)) return 1;
            var match = SequencePrefixRegex().Match(opEdText);
            return match.Success ? int.Parse(match.Groups[1].Value) : 1;
        }

        /// <summary>
        /// Tenrai hands us the raw theme line, e.g.
        /// 1: "Sparkle" by RADWIMPS (Japanese) (eps 1-6)
        /// Pulls out just the song name (kana in parens discarded).
        /// </summary>
        public static string ExtractOpEdSong(string opEdText)
        {
            if (string.IsNullOrEmpty(opEdText)) return "";
            var match = OpEdSongRegex().Match(opEdText);
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }

        /// <summary>
        /// Search query for the YouTube fallback: "song artist" with the Japanese
        /// glyphs stripped, since they only pollute the query.
        /// </summary>
        public static string BuildOpEdSearchQuery(string opEdText)
        {
            var song = ExtractOpEdSong(opEdText);
            var artistMatch = OpEdArtistRegex().Match(opEdText ?? "");
            var artist = artistMatch.Success ? artistMatch.Groups[1].Value.Trim() : "";
            var query = $"{song} {artist}".Trim();
            query = JapaneseGlyphRegex().Replace(query, " ").Trim();
            return WhitespaceRunRegex().Replace(query, " ");
        }

        [GeneratedRegex(@"\(\s*eps?\s*\.?\s*([0-9]+)\s*(?:(-)\s*([0-9]+)?\s*)?\)", RegexOptions.IgnoreCase)]
        private static partial Regex EpisodeRangeRegex();

        [GeneratedRegex(@"[A-Za-z0-9]{2,}")]
        private static partial Regex WordTokenRegex();

        [GeneratedRegex(@"^(\d+):")]
        private static partial Regex SequencePrefixRegex();

        [GeneratedRegex("\"(?:\\s*)([^\"]+?)(?:\\s*(?:\\([^)]*\\))?\\s*)\"")]
        private static partial Regex OpEdSongRegex();

        [GeneratedRegex(@"by\s+(.+?)(?:\s*\(eps|\s*$)")]
        private static partial Regex OpEdArtistRegex();

        [GeneratedRegex(@"[\u3000-\u9FFF\uFF00-\uFFEF]+")]
        private static partial Regex JapaneseGlyphRegex();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRunRegex();
    }
}
