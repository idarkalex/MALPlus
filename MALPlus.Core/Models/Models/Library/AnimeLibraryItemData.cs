using System;
using MALPlus.Models.Enums;

namespace MALPlus.Models.Models.Library
{
    public class AnimeLibraryItemData : ILibraryData
    {
        public AnimeLibraryItemData()
        {

        }

        public AnimeLibraryItemData(ILibraryData other)
        {
            Id = other.Id;
            Title = other.Title;
            AllEpisodes = other.AllEpisodes;
            ImgUrl = other.ImgUrl;
            Type = other.Type;
            RewatchingCount = other.RewatchingCount;
            GlobalScore = other.GlobalScore;
            AirStartDate = other.AirStartDate;
            Genres = other.Genres != null ? new System.Collections.Generic.List<string>(other.Genres) : new System.Collections.Generic.List<string>();
            Studios = other.Studios != null ? new System.Collections.Generic.List<string>(other.Studios) : new System.Collections.Generic.List<string>();
            AverageEpisodeDurationSeconds = other.AverageEpisodeDurationSeconds;
            Source = other.Source;
        }

        private int _id = -1;
        public string MyStartDate { get; set; }
        public string MyEndDate { get; set; }
        public string AirStartDate { get; set; }


        public int Id
        {
            get { return _id == -1 ? MalId : _id; }
            set { _id = value; }
        }

        public int MalId { get; set; }
        public string Title { get; set; }
        public AnimeStatus MyStatus { get; set; }
        public float MyScore { get; set; }
        public float GlobalScore { get; set; }
        public int MyEpisodes { get; set; }
        public int AllEpisodes { get; set; }
        public string ImgUrl { get; set; }
        public int Type { get; set; }
        public DateTime LastWatched { get; set; } = DateTime.MinValue;
        public string Notes { get; set; }

        /// <summary>MAL's free text note. See <see cref="ILibraryData.Comment" />.</summary>
        public string Comment { get; set; }
        public bool IsRewatching { get; set; }
        public string AlternateTitle { get; set; }
        public AnimePriority Priority { get; set; }
        public int RewatchingCount { get; set; }
        public System.Collections.Generic.List<string> Genres { get; set; } = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.List<string> Studios { get; set; } = new System.Collections.Generic.List<string>();
        public int AverageEpisodeDurationSeconds { get; set; }
        public string Source { get; set; }
    }
}