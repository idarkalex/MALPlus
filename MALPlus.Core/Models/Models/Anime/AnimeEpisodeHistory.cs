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
}
