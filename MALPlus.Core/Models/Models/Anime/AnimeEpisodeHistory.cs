using System.Collections.Generic;

namespace MALPlus.Models.Models.Anime
{
    public class AnimeEpisodeHistoryEntry
    {
        public string Date { get; set; }
        public double? Score { get; set; }
        public int? Replies { get; set; }
        public AnimeEpisodeVoteDistribution Votes { get; set; }
    }

    public class AnimeEpisodeVoteDistribution
    {
        public int Total { get; set; }
        public List<AnimeEpisodeVoteBucket> Scores { get; set; } = new List<AnimeEpisodeVoteBucket>();
    }

    public class AnimeEpisodeVoteBucket
    {
        public int Score { get; set; }
        public int Votes { get; set; }
        public double Percentage { get; set; }
    }

    public class EpisodeCharacterCredit
    {
        public int MalId { get; set; }
        public string Name { get; set; }
        public string ImageUrl { get; set; }
        public string Role { get; set; }
        public string VoiceActorName { get; set; }
    }

    public class EpisodeStaffCredit
    {
        public int MalId { get; set; }
        public string Name { get; set; }
        public string ImageUrl { get; set; }
        public List<string> Positions { get; set; } = new List<string>();
        public string PositionsSummary => Positions != null && Positions.Count > 0 ? string.Join(", ", Positions) : string.Empty;
    }

    public class EpisodeCreditsResult
    {
        public List<EpisodeCharacterCredit> Characters { get; set; } = new List<EpisodeCharacterCredit>();
        public List<EpisodeStaffCredit> Staff { get; set; } = new List<EpisodeStaffCredit>();
        public bool HasAny => (Characters != null && Characters.Count > 0) || (Staff != null && Staff.Count > 0);
    }
}
