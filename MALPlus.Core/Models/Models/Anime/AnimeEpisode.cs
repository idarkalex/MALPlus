using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization;

namespace MALPlus.Models.Models.Anime
{

    public class AnimeEpisode : INotifyPropertyChanged
    {
        [JsonPropertyName("episode_id")] public long EpisodeId { get; set; }
        [JsonPropertyName("title")] public string Title { get; set; }
        [JsonPropertyName("title_japanese")] public string TitleJapanese { get; set; }
        [JsonPropertyName("title_romanji")] public string TitleRomanji { get; set; }
        [JsonPropertyName("filler")] public bool Filler { get; set; }
        [JsonPropertyName("recap")] public bool Recap { get; set; }
        [JsonPropertyName("video_url")] public string VideoUrl { get; set; }
        [JsonPropertyName("forum_url")] public string ForumUrl { get; set; }
        [JsonPropertyName("aired")] public DateTime? AiredDate { get; set; }
        [JsonPropertyName("score")] public double? Score { get; set; }
        [JsonPropertyName("replies")] public int? Replies { get; set; }
        [JsonPropertyName("synopsis")] public string Synopsis { get; set; }

        [JsonIgnore] private bool _isTopEpisode;
        [JsonIgnore]
        public bool IsTopEpisode
        {
            get => _isTopEpisode;
            set
            {
                if (_isTopEpisode == value) return;
                _isTopEpisode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ScoreLabel));
                OnPropertyChanged(nameof(ScoreChipBackground));
                OnPropertyChanged(nameof(ScoreChipStroke));
                OnPropertyChanged(nameof(ScoreChipText));
            }
        }

        [JsonIgnore]
        public bool HasScore => Score.HasValue && Score.Value > 0;

        [JsonIgnore]
        public string ScoreLabel
        {
            get
            {
                if (!HasScore) return string.Empty;
                var val = Score.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                return IsTopEpisode ? $"★ {val} · Top" : $"★ {val}";
            }
        }

        [JsonIgnore]
        public string ScoreTierHex => GetScoreTierHex(Score);

        [JsonIgnore]
        public string ScoreChipBackground => HasScore ? "#26" + ScoreTierHex.Substring(1) : "#200066FF";

        [JsonIgnore]
        public string ScoreChipStroke => IsTopEpisode
            ? "#CCFBBF24"
            : (HasScore ? "#80" + ScoreTierHex.Substring(1) : "#660066FF");

        [JsonIgnore]
        public string ScoreChipText => ScoreTierHex switch
        {
            "#FBBF24" => "#FDE68A",
            "#2E9E5B" => "#6EE7B7",
            "#3B82F6" => "#93C5FD",
            "#F97316" => "#FDBA74",
            "#EF4444" => "#FCA5A5",
            _ => "#93C5FD"
        };

        /// <summary>
        ///     Absolute MAL 1–5 episode score tiers so high-scoring shows (e.g. Frieren) are not
        ///     penalized against their own high average.
        /// </summary>
        public static string GetScoreTierHex(double? score)
        {
            if (!score.HasValue || score.Value <= 0) return "#3B82F6";
            var s = score.Value;
            if (s >= 4.65) return "#FBBF24"; // Top
            if (s >= 4.25) return "#2E9E5B"; // Great
            if (s >= 3.85) return "#3B82F6"; // Good
            if (s >= 3.45) return "#F97316"; // Mixed
            return "#EF4444";                // Weak
        }

        [JsonIgnore] private bool _isWatched;
        [JsonIgnore]
        public bool IsWatched
        {
            get => _isWatched;
            set
            {
                if (_isWatched == value) return;
                _isWatched = value;
                OnPropertyChanged();
                RaiseWatchedVisualChanged();
            }
        }

        [JsonIgnore] private bool _isSkipped;
        [JsonIgnore]
        public bool IsSkipped
        {
            get => _isSkipped;
            set
            {
                if (_isSkipped == value) return;
                _isSkipped = value;
                OnPropertyChanged();
                RaiseWatchedVisualChanged();
            }
        }

        public static Func<bool> HideSpoilersEnabledProvider { get; set; }

        [JsonIgnore] private bool _spoilerRevealed;
        [JsonIgnore]
        public bool SpoilerRevealed
        {
            get => _spoilerRevealed;
            set
            {
                if (_spoilerRevealed == value) return;
                _spoilerRevealed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSpoilerHidden));
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }

        [JsonIgnore]
        public bool IsSpoilerHidden => (HideSpoilersEnabledProvider?.Invoke() ?? false) && !IsWatched && !IsSkipped && !SpoilerRevealed;

        [JsonIgnore]
        public string DisplayTitle => IsSpoilerHidden ? $"Episode {EpisodeId}" : Title;

        public void RaiseWatchedVisualChanged()
        {
            OnPropertyChanged(nameof(CanToggleWatched));
            OnPropertyChanged(nameof(WatchedToggleGlyph));
            OnPropertyChanged(nameof(WatchedToggleColor));
            OnPropertyChanged(nameof(WatchedToggleFontSize));
            OnPropertyChanged(nameof(TitleOpacity));
            OnPropertyChanged(nameof(IsSpoilerHidden));
            OnPropertyChanged(nameof(DisplayTitle));
        }

        [JsonIgnore]
        public bool CanToggleWatched => IsWatched || IsSkipped;

        [JsonIgnore]
        public double TitleOpacity => IsWatched ? 0.55 : 1.0;

        [JsonIgnore]
        public string WatchedToggleGlyph => IsWatched ? "✓" : "−";

        [JsonIgnore]
        public string WatchedToggleColor => IsWatched ? "#2E9E5B" : "#F87171";

        [JsonIgnore]
        public double WatchedToggleFontSize => IsWatched ? 18 : 20;

        [JsonIgnore]
        public string AiredLabel
        {
            get
            {
                if (!AiredDate.HasValue) return "—";
                var local = AiredDate.Value.Kind == DateTimeKind.Utc
                    ? AiredDate.Value.ToLocalTime()
                    : AiredDate.Value;
                // The UI is English regardless of the device locale, so do not let the
                // Spanish/Portuguese short month names leak in ("26 sept", "29 ago").
                //
                // The two digit year is there because an episode list without one is genuinely
                // ambiguous: One Piece is a fifty episode row of "27 Sep" values across four
                // different years, and a two digit year costs four characters to disambiguate
                // them. Rendered as 25 rather than 2025 to keep the card from wrapping.
                return $"{local.Day} {InvariantMonths[local.Month - 1]} {local.Year % 100:00}";
            }
        }

        private static readonly string[] InvariantMonths =
        {
            "Jan", "Feb", "Mar", "Apr", "May", "Jun",
            "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"
        };

        [JsonIgnore]
        public bool HasAiredLabel => AiredDate.HasValue;

        public event PropertyChangedEventHandler PropertyChanged;

        public void RaiseAiredLabelChanged()
        {
            OnPropertyChanged(nameof(AiredLabel));
            OnPropertyChanged(nameof(HasAiredLabel));
        }

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
