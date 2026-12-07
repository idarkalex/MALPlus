using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace MALPlus.Models.Models.ApiResponses
{

    public class SearchEverywhereResponse
    {
        [JsonPropertyName("categories")] public List<Category> Categories { get; set; }
    }

    public class Payload
    {
        [JsonPropertyName("media_type")] public string MediaType { get; set; }
        [JsonPropertyName("start_year")] public int StartYear { get; set; }
        private string _aired;
        [JsonPropertyName("aired")]
        public string Aired
        {
            get => _aired;
            set => _aired = SanitizeDate(value);
        }
        [JsonPropertyName("score")] public string Score { get; set; }
        [JsonPropertyName("status")] public string Status { get; set; }
        [JsonPropertyName("published")] public string Published { get; set; }
        [JsonPropertyName("related_works")] public List<string> RelatedWorks { get; set; }
        [JsonPropertyName("favorites")] public int Favorites { get; set; }
        [JsonPropertyName("alternative_name")] public string AlternativeName { get; set; }
        [JsonPropertyName("birthday")] public string Birthday { get; set; }

        private static string SanitizeDate(string date)
        {
            if (string.IsNullOrEmpty(date))
                return date;
            var tIndex = date.IndexOf('T');
            return tIndex > 0 ? date.Substring(0, tIndex) : date;
        }
    }

    public class Item
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("type")] public string Type { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("url")] public string Url { get; set; }
        [JsonPropertyName("image_url")] public string ImageUrl { get; set; }
        [JsonPropertyName("thumbnail_url")] public string ThumbnailUrl { get; set; }
        [JsonPropertyName("payload")] public Payload Payload { get; set; }
        [JsonPropertyName("es_score")] public double EsScore { get; set; }
    }

    public class Category
    {
        public string Type { get; set; }
        public List<Item> Items { get; set; }
    }
}
