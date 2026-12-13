using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Notifications;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        public string MyEpisodesBind => $"{MyEpisodes}/{AllEpisodesBind}";

/// <summary>
        ///     Total of episodes or chapters, or "?" when MAL does not track one. AllEpisodes already
        ///     carries the official num_episodes/num_chapters (see ExtractData), and long running shows
        ///     like One Piece simply have none there, so guessing is not an option: the episode list
        ///     stores MAL database ids rather than episode numbers, and the schedule feed carries no
        ///     episode list at all for them.
        /// </summary>
        public string AllEpisodesBind => AllEpisodes > 0 ? AllEpisodes.ToString() : "?";

        public bool ShowHeroEpisodesChip => AnimeMode && !string.Equals(Type, "Movie", StringComparison.OrdinalIgnoreCase);

        public string HeroEpisodesChipBind => AllEpisodes == 1 ? "1 EP" : $"{AllEpisodesBind} EPS";

        /// <summary>
        ///     The hero stepper is always on. It used to be bound to the inverse of
        ///     <c>AddAnimeVisibility</c>, so an entry that was not on the list showed no counter at
        ///     all and the only route to "watched 1" was adding the entry first. At zero it now reads
        ///     "Not on list" and the plus button is what starts the entry.
        /// </summary>
        public bool IsEpisodeStepperVisible => true;

/// <summary>
    ///     What the counter in the hero reads.
    /// </summary>
    /// <remarks>
    ///     Always the count, including off the list, where it is a plain 0/12. It used to read "Not
    ///     on list" there, and that was worse than the alternative for two reasons: the pill is the
    ///     one control that is always visible, so saying it is off the list twice went against having
    ///     a status field already saying so, and a 0 is the honest reading of an entry the user has
    ///     not started. The plus next to it is what changes it.
    /// </remarks>
    public string MyEpisodesStepperBind => MyEpisodesBind;

        /// <summary>
        ///     Fraction of the series watched or read, from 0 to 1. Zero when MAL does not know a
        ///     total, because a line with no denominator would be a guess.
        /// </summary>
        public double HeroProgressFraction
        {
            get
            {
                if (AllEpisodes <= 0 || MyEpisodes <= 0)
                    return 0;
                return Math.Min(1.0, (double)MyEpisodes / AllEpisodes);
            }
        }

        /// <summary>
        ///     True only while the entry is in progress: started, not finished, and with a known
        ///     total. Movies and entries nobody has started have no line to draw.
        /// </summary>
        public bool IsHeroProgressVisible
        {
            get
            {
                if (AllEpisodes <= 0 || MyEpisodes <= 0 || MyEpisodes >= AllEpisodes)
                    return false;
                return MyStatus == AnimeStatus.Watching
                       || MyStatus == AnimeStatus.OnHold
                       || MyStatus == AnimeStatus.Dropped;
            }
        }

        /// <summary>
        ///     The plus button doubles as "start this entry" while it is off the list.
        /// </summary>
        public bool IsStepperStartCommand => AddAnimeVisibility;

        public int MyEpisodes
        {
            get { return _animeItemReference?.MyEpisodes ?? 0; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyEpisodes = value;
                RaisePropertyChanged(() => MyEpisodes);
                RaisePropertyChanged(() => MyEpisodesBind);
                // The hero stepper is bound to MyEpisodesStepperBind and not to MyEpisodesBind, so
                // notifying only the latter left the pill frozen on whatever it was showing when the
                // entry opened, which is the previous anime's count. It is computed from the same two
                // things, so it has to be told about both of them changing.
                RaisePropertyChanged(() => MyEpisodesStepperBind);
                RaisePropertyChanged(() => IsIncrementButtonEnabled);
                RaisePropertyChanged(() => IsDecrementButtonEnabled);
                RaisePropertyChanged(() => HeroProgressFraction);
                RaisePropertyChanged(() => IsHeroProgressVisible);
                RefreshEpisodesWatchedState();
            }
        }

        /// <summary>
        ///     What the hero's STATUS field reads.
        /// </summary>
        /// <remarks>
        ///     Off the list it says so, rather than falling through to the enum. With no entry
        ///     behind it, <see cref="MyStatus" /> answers AllOrAiring, which is the filter meaning of
        ///     "All" and printed as such next to STATUS on an entry nobody follows. An entry just
        ///     deleted reads the same way, which is the point: removing it leaves nothing behind to
        ///     say anything else.
        /// </remarks>
        public string MyStatusBind => AddAnimeVisibility
            ? "Not on list"
            : Utils.Utilities.StatusToString((int)MyStatus, !AnimeMode, IsRewatching);

        public string StatusDisplayBind => MyStatusBind;

        public AnimeStatus MyStatus
        {
            get { return _animeItemReference?.MyStatus ?? AnimeStatus.AllOrAiring; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyStatus = value;
                RaisePropertyChanged(() => MyStatus);
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => IsRewatchingButtonVisibility);
                RaisePropertyChanged(() => IsIncrementButtonEnabled);
                RaisePropertyChanged(() => IsDecrementButtonEnabled);
                RaisePropertyChanged(() => HeroProgressFraction);
                RaisePropertyChanged(() => IsHeroProgressVisible);
            }
        }

        public string MyScoreBind
            =>
                MyScore == 0
                    ? "Unranked"
                    : $"{MyScore.ToString(Settings.SelectedApiType == ApiType.Mal ? "N0" : "N1", System.Globalization.CultureInfo.InvariantCulture)}/{(Settings.SelectedApiType == ApiType.Mal ? "10" : "5")}";

        public bool IsMyScoreSet => MyScore != 0;

        public float MyScore
        {
            get { return _animeItemReference?.MyScore ?? 0; }
            set
            {
                _animeItemReference.MyScore = value;
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
            }
        }

        public string MyVolumesBind => $"{MyVolumes}/{(AllVolumes == 0 ? "?" : AllVolumes.ToString())}";

        public int MyVolumes
        {
            get { return _animeItemReference?.MyVolumes ?? 0; }
            set
            {
                _animeItemReference.MyVolumes = value;
                RaisePropertyChanged(() => MyVolumesBind);
            }
        }

        private ObservableCollection<string> _myTags;

        public ObservableCollection<string> MyTags
        {
            get { return _myTags; }
            set
            {
                _myTags = value;
                RaisePropertyChanged(() => MyTags);
            }
        }

        private string _status1Label = "Watching";

        public string Status1Label
        {
            get { return _status1Label; }
            set
            {
                _status1Label = value;
                RaisePropertyChanged(() => Status1Label);
            }
        }

        private string _status5Label = "Plan to watch";

        public string Status5Label
        {
            get { return _status5Label; }
            set
            {
                _status5Label = value;
                RaisePropertyChanged(() => Status5Label);
            }
        }

        private string _watchedEpsLabel = "Watched episodes";

        public string WatchedEpsLabel
        {
            get { return _watchedEpsLabel; }
            set
            {
                _watchedEpsLabel = value;
                RaisePropertyChanged(() => WatchedEpsLabel);
            }
        }

        private string _updateEpsUpperLabel = "Watched episodes";

        public string UpdateEpsUpperLabel
        {
            get { return _updateEpsUpperLabel; }
            set
            {
                _updateEpsUpperLabel = value;
                RaisePropertyChanged(() => UpdateEpsUpperLabel);
            }
        }

        private bool _loadingUpdate;

        public bool LoadingUpdate
        {
            get { return _loadingUpdate; }
            set
            {
                _loadingUpdate = value;
                RaisePropertyChanged(() => LoadingUpdate);
            }
        }

        private string _synopsis;

        public string Synopsis
        {
            get { return _synopsis; }
            set
            {
                _synopsis = value;
                _synopsisExpanded = false;
                RaisePropertyChanged(() => Synopsis);
                RaiseSynopsisToggle();
            }
        }

        /// <summary>
        ///     Four lines of synopsis, then a Show more. A MAL synopsis is three paragraphs of
        ///     MAL Rewrite prose for a long show and five for a short one, so printing all of it
        ///     pushes everything else on the page under a wall of text. The label keeps the WHOLE
        ///     synopsis and only caps MaxLines, so the app does the ellipsis and the expanded state
        ///     is the same text with no truncation artefacts.
        /// </summary>
        private const int SynopsisCollapsedLines = 4;

        /// <summary>
        ///     Roughly what four lines hold at 13px on a phone (~40 chars per line).
        ///     Also accounts for newlines and multi-line wrapping so shorter synopses
        ///     with line breaks or 4+ visual lines still reveal the Show more toggle.
        /// </summary>
        private const int SynopsisCollapseThreshold = 160;

        private static bool ShouldShowSynopsisToggle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (text.Length > SynopsisCollapseThreshold)
                return true;

            var lines = text.Split('\n');
            if (lines.Length > SynopsisCollapsedLines)
                return true;

            int estimatedLines = 0;
            foreach (var line in lines)
            {
                estimatedLines += Math.Max(1, (int)Math.Ceiling(line.Length / 40.0));
                if (estimatedLines > SynopsisCollapsedLines)
                    return true;
            }

            return false;
        }

        private bool _synopsisExpanded;

        public bool SynopsisExpanded => _synopsisExpanded;
        public int SynopsisMaxLines => _synopsisExpanded ? int.MaxValue : SynopsisCollapsedLines;
        public string SynopsisToggleText => _synopsisExpanded ? "Show less" : "Show more";
        public bool SynopsisToggleVisible => ShouldShowSynopsisToggle(_synopsis);

        public void SetSynopsisExpanded()
        {
            _synopsisExpanded = !_synopsisExpanded;
            RaiseSynopsisToggle();
        }

        private void RaiseSynopsisToggle()
        {
            RaisePropertyChanged(() => SynopsisExpanded);
            RaisePropertyChanged(() => SynopsisMaxLines);
            RaisePropertyChanged(() => SynopsisToggleText);
            RaisePropertyChanged(() => SynopsisToggleVisible);
        }
    }
}
