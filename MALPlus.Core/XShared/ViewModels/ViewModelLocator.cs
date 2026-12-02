using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using MALPlus.Models.Enums;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using MALPlus.XShared.Utils;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels.Clubs;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.XShared.ViewModels.Forums;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.XShared.ViewModels
{
    public class ViewModelLocator
    {
        /// <summary>
        ///     Initializes a new instance of the ViewModelLocator class.
        /// </summary>
        public static void RegisterBase()
        {

            AppServices.Services.AddSingleton<RecommendationsViewModel>();
            AppServices.Services.AddSingleton<SearchPageViewModel>();
            AppServices.Services.AddSingleton<CalendarPageViewModel>();
            AppServices.Services.AddSingleton<MalArticlesViewModel>();
            AppServices.Services.AddSingleton<MalMessagingViewModel>();
            AppServices.Services.AddSingleton<MalMessageDetailsViewModel>();
            AppServices.Services.AddSingleton<AnimeDetailsPageViewModel>();
            AppServices.Services.AddSingleton<AnimeListViewModel>();
            AppServices.Services.AddSingleton<ForumIndexViewModel>();
            AppServices.Services.AddSingleton<ForumsMainViewModel>();
            AppServices.Services.AddSingleton<ForumBoardViewModel>();
            AppServices.Services.AddSingleton<ForumTopicViewModel>();
            AppServices.Services.AddSingleton<ForumsStarredMessagesViewModel>();
            AppServices.Services.AddSingleton<ForumNewTopicViewModel>();
            AppServices.Services.AddSingleton<HistoryViewModel>();
            AppServices.Services.AddSingleton<CharacterDetailsViewModel>();
            AppServices.Services.AddSingleton<StaffDetailsViewModel>();
            AppServices.Services.AddSingleton<CharacterSearchViewModel>();
            AppServices.Services.AddSingleton<ProfilePageViewModel>();
            AppServices.Services.AddSingleton<LogInViewModel>();
            AppServices.Services.AddSingleton<WallpapersViewModel>();
            AppServices.Services.AddSingleton<PopularVideosViewModel>();
            AppServices.Services.AddSingleton<FriendsFeedsViewModel>();
            AppServices.Services.AddSingleton<NotificationsHubViewModel>();
            AppServices.Services.AddSingleton<ListComparisonViewModel>();
            AppServices.Services.AddSingleton<FriendsPageViewModel>();
            AppServices.Services.AddSingleton<ClubIndexViewModel>();
            AppServices.Services.AddSingleton<ClubDetailsViewModel>();
            AppServices.Services.AddSingleton<SearchEverywhereViewModel>();

            ResourceLocator.RegisterBase();
        }

        public static bool Mobile { get; set; }

        public static MainViewModelBase GeneralMain => AppServices.Get<MainViewModelBase>();

        public static IHamburgerViewModel GeneralHamburger => AppServices.Get<IHamburgerViewModel>();

        public static INavMgr NavMgr => AppServices.Get<INavMgr>();

        public static AnimeDetailsPageViewModel AnimeDetails => AppServices.Get<AnimeDetailsPageViewModel>();

        public static AnimeListViewModel AnimeList => AppServices.Get<AnimeListViewModel>();

        public static AnimeListViewModel MangaList => AppServices.Get<AnimeListViewModel>("manga");

        public static ProfilePageViewModel ProfilePage => AppServices.Get<ProfilePageViewModel>();

        public static RecommendationsViewModel Recommendations
            => AppServices.Get<RecommendationsViewModel>();

        public static SearchPageViewModel SearchPage => AppServices.Get<SearchPageViewModel>();

        public static CalendarPageViewModel CalendarPage
            => AppServices.Get<CalendarPageViewModel>();

        public static MalArticlesViewModel MalArticles
            => AppServices.Get<MalArticlesViewModel>();

        public static MalMessagingViewModel MalMessaging
            => AppServices.Get<MalMessagingViewModel>();

        public static MalMessageDetailsViewModel MalMessageDetails
            => AppServices.Get<MalMessageDetailsViewModel>();

        public static HistoryViewModel History
            => AppServices.Get<HistoryViewModel>();

        public static CharacterDetailsViewModel CharacterDetails
            => AppServices.Get<CharacterDetailsViewModel>();

        public static StaffDetailsViewModel StaffDetails
            => AppServices.Get<StaffDetailsViewModel>();

        public static CharacterSearchViewModel CharacterSearch
            => AppServices.Get<CharacterSearchViewModel>();

        public static SearchEverywhereViewModel SearchEverywhereViewModel
            => AppServices.Get<SearchEverywhereViewModel>();

        public static LogInViewModel LogIn
            => AppServices.Get<LogInViewModel>();

        public static SettingsViewModelBase Settings
            => AppServices.Get<SettingsViewModelBase>();

        public static WallpapersViewModel Wallpapers
            => AppServices.Get<WallpapersViewModel>();

        public static PopularVideosViewModel PopularVideos
            => AppServices.Get<PopularVideosViewModel>();

        public static FriendsFeedsViewModel FriendsFeeds
            => AppServices.Get<FriendsFeedsViewModel>();

        public static NotificationsHubViewModel NotificationsHub
            => AppServices.Get<NotificationsHubViewModel>();

        public static ListComparisonViewModel Comparison
            => AppServices.Get<ListComparisonViewModel>();

        public static FriendsPageViewModel Friends
            => AppServices.Get<FriendsPageViewModel>();

        public static ClubIndexViewModel ClubIndex
            => AppServices.Get<ClubIndexViewModel>();

        public static ClubDetailsViewModel ClubDetails
            => AppServices.Get<ClubDetailsViewModel>();


        //Forums

        public static ForumsMainViewModel ForumsMain
            => AppServices.Get<ForumsMainViewModel>();

        public static ForumIndexViewModel ForumsIndex
            => AppServices.Get<ForumIndexViewModel>();

        public static ForumBoardViewModel ForumsBoard
            => AppServices.Get<ForumBoardViewModel>();

        public static ForumTopicViewModel ForumsTopic
            => AppServices.Get<ForumTopicViewModel>();

        public static ForumNewTopicViewModel ForumsNewTopic
            => AppServices.Get<ForumNewTopicViewModel>();

        public static ForumsStarredMessagesViewModel StarredMessages
            => AppServices.Get<ForumsStarredMessagesViewModel>();
    }
}