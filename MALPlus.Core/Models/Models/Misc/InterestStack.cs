using System;
using System.Collections.Generic;

namespace MALPlus.Models.Models.Misc
{
    public class InterestStackSummary
    {
        public int MalId { get; set; }
        public string Url { get; set; }
        public string StackType { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string AuthorUsername { get; set; }
        public string AuthorUrl { get; set; }
        public bool IsOfficial { get; set; }
        public bool IsChallenge { get; set; }
        public bool IsSpoiler { get; set; }
        public int RestackCount { get; set; }
        public int EntryCount { get; set; }
        public DateTime? CreatedAt { get; set; }

        public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
        public bool IsAnime => !string.Equals(StackType, "manga", StringComparison.OrdinalIgnoreCase);

        public string MetaLine
        {
            get
            {
                var parts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(AuthorUsername))
                    parts.Add($"by {AuthorUsername}");
                parts.Add(EntryCount == 1 ? "1 entry" : $"{EntryCount} entries");
                if (RestackCount > 0)
                    parts.Add(RestackCount == 1 ? "1 restack" : $"{RestackCount} restacks");
                return string.Join(" · ", parts);
            }
        }

        public string BadgeText
        {
            get
            {
                if (IsOfficial) return "Official";
                if (IsChallenge) return "Challenge";
                if (IsSpoiler) return "Spoiler";
                return string.Empty;
            }
        }

        public bool HasBadge => !string.IsNullOrEmpty(BadgeText);
    }

    public class InterestStackEntry
    {
        public int Position { get; set; }
        public int MalId { get; set; }
        public string Url { get; set; }
        public string ImageUrl { get; set; }
        public string Title { get; set; }
        public string TitleEnglish { get; set; }
        public string Type { get; set; }
        public int? AuthorScore { get; set; }
        public string Note { get; set; }
        public int? Episodes { get; set; }
        public int? AiredFromYear { get; set; }
        public bool IsAnime { get; set; } = true;

        public string DisplayTitle => !string.IsNullOrWhiteSpace(TitleEnglish) ? TitleEnglish : Title;
        public bool HasNote => !string.IsNullOrWhiteSpace(Note);
        public bool HasAuthorScore => AuthorScore.HasValue && AuthorScore.Value > 0;
        public string AuthorScoreText => HasAuthorScore ? $"★ {AuthorScore.Value}" : string.Empty;

        public string SubtitleLine
        {
            get
            {
                var parts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(Type))
                    parts.Add(Type);
                if (AiredFromYear.HasValue && AiredFromYear.Value > 0)
                    parts.Add(AiredFromYear.Value.ToString());
                if (Episodes.HasValue && Episodes.Value > 0)
                    parts.Add(IsAnime ? $"{Episodes.Value} ep" : $"{Episodes.Value} ch");
                return string.Join(" · ", parts);
            }
        }

        public bool HasSubtitle => !string.IsNullOrEmpty(SubtitleLine);
    }

    public class InterestStackDetail : InterestStackSummary
    {
        public List<InterestStackEntry> Entries { get; set; } = new List<InterestStackEntry>();
    }
}
