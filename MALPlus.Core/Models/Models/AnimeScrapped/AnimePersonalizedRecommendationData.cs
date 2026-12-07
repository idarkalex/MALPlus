using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json.Serialization;

namespace MALPlus.Models.Models.AnimeScrapped
{
    public class AnimePersonalizedRecommendationData
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }
        [JsonPropertyName("title")]
        public string Title { get; set; }
        [JsonPropertyName("path")]
        public string Url { get; set; }
        [JsonPropertyName("image")]
        public string ImgUrl { get; set; }
        [JsonPropertyName("bundle")]
        public string Bundle { get; set; }
    }
}
