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
        public float GlobalScore
        {
            get { return _globalScore; }
            set
            {
                if (_animeItemReference != null)
                    _animeItemReference.GlobalScore = value;
                _globalScore = value;
                RaisePropertyChanged(() => GlobalScore);
                RaisePropertyChanged(() => GlobalScoreBind);
            }
        }

        public string GlobalScoreBind
            => GlobalScore == 0 ? "—" : GlobalScore.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

        private bool _loadingGlobal;

        public bool LoadingGlobal
        {
            get { return _loadingGlobal; }
            set
            {
                _loadingGlobal = value;
                RaisePropertyChanged(() => LoadingGlobal);
            }
        }

        public bool MalApiSpecificControlsVisibility
            => Settings.SelectedApiType == ApiType.Mal ? true : false;


        private bool _loadingDetails = false;

        public bool LoadingDetails
        {
            get { return _loadingDetails; }
            set
            {
                _loadingDetails = value;
                RaisePropertyChanged(() => LoadingDetails);
            }
        }

        private bool _loadingEpisodes = false;

        public bool LoadingEpisodes
        {
            get { return _loadingEpisodes; }
            set
            {
                _loadingEpisodes = value;
                RaisePropertyChanged(() => LoadingEpisodes);
            }
        }

        private bool _loadingReviews = false;

        public bool LoadingReviews
        {
            get { return _loadingReviews; }
            set
            {
                _loadingReviews = value;
                RaisePropertyChanged(() => LoadingReviews);
            }
        }

        private bool _loadingRelated = false;

        public bool LoadingRelated
        {
            get { return _loadingRelated; }
            set
            {
                _loadingRelated = value;
                RaisePropertyChanged(() => LoadingRelated);
            }
        }

        private bool _loadingHummingbirdImage = false;

        public bool LoadingHummingbirdImage
        {
            get { return _loadingHummingbirdImage; }
            set
            {
                _loadingHummingbirdImage = value;
                RaisePropertyChanged(() => LoadingHummingbirdImage);
            }
        }

        private bool _loadingRecommendations = false;

        public bool LoadingRecommendations
        {
            get { return _loadingRecommendations; }
            set
            {
                _loadingRecommendations = value;
                RaisePropertyChanged(() => LoadingRecommendations);
            }
        }

        private bool _detailedDataVisibility;

        public bool DetailedDataVisibility
        {
            get { return _detailedDataVisibility; }
            set
            {
                _detailedDataVisibility = value;
                RaisePropertyChanged(() => DetailedDataVisibility);
            }
        }

        private bool _detailsAvailable;

        public bool DetailsAvailable
        {
            get { return _detailsAvailable; }
            private set
            {
                _detailsAvailable = value;
                RaisePropertyChanged(() => DetailsAvailable);
            }
        }

        private bool _charactersGridVisibility = false;

        public bool CharactersGridVisibility
        {
            get { return _charactersGridVisibility; }
            set
            {
                _charactersGridVisibility = value;
                RaisePropertyChanged(() => CharactersGridVisibility);
            }
        }

        private bool _mangaCharacterGridVisibility = false;

        public bool MangaCharacterGridVisibility
        {
            get { return _mangaCharacterGridVisibility; }
            set
            {
                _mangaCharacterGridVisibility = value;
                RaisePropertyChanged(() => MangaCharacterGridVisibility);
            }
        }

        private bool _loadingCharactersVisibility = false;

        public bool LoadingCharactersVisibility
        {
            get { return _loadingCharactersVisibility; }
            set
            {
                _loadingCharactersVisibility = value;
                RaisePropertyChanged(() => LoadingCharactersVisibility);
                // Both "Show all" buttons depend on this flag; without raising
                // them here the staff button stayed hidden after loading
                // finished (it was last evaluated while loading was true).
                RaisePropertyChanged(() => ShowAllCharactersButtonVisible);
                RaisePropertyChanged(() => ShowAllStaffButtonVisible);
            }
        }

        private bool _loadCharactersButtonVisibility;

        public bool LoadCharactersButtonVisibility
        {
            get { return _loadCharactersButtonVisibility; }
            set
            {
                _loadCharactersButtonVisibility = value;
                RaisePropertyChanged(() => LoadCharactersButtonVisibility);
            }
        }


        private bool _loadingVideosVisibility = false;

        public bool LoadingVideosVisibility
        {
            get { return _loadingVideosVisibility; }
            set
            {
                _loadingVideosVisibility = value;
                RaisePropertyChanged(() => LoadingVideosVisibility);
            }
        }

        private bool _noVideosNoticeVisibility ;

        public bool NoVideosNoticeVisibility
        {
            get { return _noVideosNoticeVisibility; }
            set
            {
                _noVideosNoticeVisibility = value;
                RaisePropertyChanged(() => NoVideosNoticeVisibility);
            }
        }


        public bool ReviewsListViewVisibility
            => Settings.DetailsListReviewsView ? true : false;

        public bool RecomsListViewVisibility
            => Settings.DetailsListRecomsView ? true : false;

        private DateTimeOffset _startDateTimeOffset; //= DateTimeOffset.Parse("2015-09-10");
        public bool StartDateValid;

        public DateTimeOffset StartDateTimeOffset
        {
            get { return _startDateTimeOffset; }
            set
            {
                _startDateTimeOffset = value;
                _animeItemReference.StartDate = value.ToString("yyyy-MM-dd");
                StartDateValid = true;
                LaunchUpdate();
                RaisePropertyChanged(() => StartDateTimeOffset);
                RaisePropertyChanged(() => MyStartDate);
                UpdateUserDatesInDetailsRows();
            }
        }

        private DateTimeOffset _endDateTimeOffset;
        public bool EndDateValid;

        public DateTimeOffset EndDateTimeOffset
        {
            get { return _endDateTimeOffset; }
            set
            {
                _endDateTimeOffset = value;
                _animeItemReference.EndDate = value.ToString("yyyy-MM-dd");
                EndDateValid = true;
                LaunchUpdate();
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
                UpdateUserDatesInDetailsRows();
            }
        }

        private string _watchedEpsInput;

        public string WatchedEpsInput
        {
            get { return _watchedEpsInput; }
            set
            {
                _watchedEpsInput = value;
                RaisePropertyChanged(() => WatchedEpsInput);
            }
        }

        private string _readVolumesInput;

        public string ReadVolumesInput
        {
            get { return _readVolumesInput; }
            set
            {
                _readVolumesInput = value;
                RaisePropertyChanged(() => ReadVolumesInput);
            }
        }

        private string _newTagInput;

        public string NewTagInput
        {
            get { return _newTagInput; }
            set
            {
                _newTagInput = value;
                RaisePropertyChanged(() => NewTagInput);
            }
        }

        private bool _watchedEpsInputNoticeVisibility;

        public bool WatchedEpsInputNoticeVisibility
        {
            get { return _watchedEpsInputNoticeVisibility; }
            set
            {
                _watchedEpsInputNoticeVisibility = value;
                RaisePropertyChanged(() => WatchedEpsInputNoticeVisibility);
            }
        }

        private bool _myDetailsVisibility;

        public bool MyDetailsVisibility
        {
            get { return _myDetailsVisibility; }
            set
            {
                _myDetailsVisibility = value;
                RaisePropertyChanged(() => MyDetailsVisibility);
            }
        }

        private bool _addAnimeVisibility;

        public bool AddAnimeVisibility
        {
            get { return _addAnimeVisibility; }
set
                {
                    _addAnimeVisibility = value;
                    RaisePropertyChanged(() => AddAnimeVisibility);
                    // The stepper reads one of two strings depending on this flag, so it has to be told when
                    // the flag turns over: coming back from adding an entry to the list was the other half of
                    // the pill showing whatever the previous entry said.
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                    // MyStatusBind reads this flag too, and the hero's STATUS field is bound to it.
                    // Adding or removing an entry has to redraw that word too, not only the counter.
                    RaisePropertyChanged(() => MyStatusBind);
                    RaisePropertyChanged(() => StatusDisplayBind);
                }
        }
    }
}
