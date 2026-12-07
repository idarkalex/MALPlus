using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries.Profile;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{
    public sealed partial class ProfilePageViewModel
    {
        private bool _emptyFavAnimeNoticeVisibility;

        private bool _emptyFavCharactersNoticeVisibility;

        private bool _emptyFavMangaNoticeVisibility;

        private bool _emptyFavPeopleNoticeVisibility;

        private bool _emptyRecentAnimeNoticeVisibility;

        private bool _emptyRecentMangaNoticeVisibility;
        private List<AnimeItemViewModel> _favAnime;
        private List<AnimeItemViewModel> _favManga;


        private bool _loadingVisibility;

        private List<int> _mangaChartValues = new List<int>();

        private ICommand _navigateDetailsCommand;

        private ICommand _navAnimeListCommand;

        private ICommand _navMangaListCommand;

        private ICommand _navigateHistoryCommand;

        public ICommand NavigateHistoryCommand
            =>
                _navigateHistoryCommand ??
                (_navigateHistoryCommand =
                    new RelayCommand(
                        () =>
                        {
                            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageHistory,
                                new HistoryNavigationArgs {Source = CurrentData.User.Name});
                            ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                                new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                        }));

        private ICommand _sendCommentCommand;

        public ICommand SendCommentCommand => _sendCommentCommand ?? (_sendCommentCommand = new RelayCommand(async () =>
        {
            if (string.IsNullOrEmpty(CommentText))
                return;
            IsSendCommentButtonEnabled = false;
            if (await
                ProfileCommentQueries.SendComment(CurrentData.User?.Name ?? Credentials.UserName,
                    CurrentData.ProfileMemId,
                    CommentText))
            {
                CommentText = "";
                await CurrentData.UpdateComments();
                MalComments = new ObservableCollection<MalComment>(CurrentData.Comments);
            }
            IsSendCommentButtonEnabled = true;
        }));

        private ICommand _deleteCommentCommand;

        public ICommand DeleteCommentCommand
            => _deleteCommentCommand ?? (_deleteCommentCommand = new RelayCommand<MalComment>(async comment =>
            {
                if (await ProfileCommentQueries.DeleteComment(comment.Id))
                {
                    MalComments.Remove(comment);
                    var data = CurrentData;
                    data.Comments = MalComments.ToList();
                    DataCache.SaveProfileData(_currUser, data);
                }
            }));

        private ICommand _naviagateComparisonCommand;

        public ICommand NavigateComparisonCommand
            => _naviagateComparisonCommand ?? (_naviagateComparisonCommand = new RelayCommand(() =>
            {
                ViewModelLocator.NavMgr.RegisterBackNav(PageIndex.PageProfile,
                    new ProfilePageNavigationArgs {TargetUser = CurrentData.User.Name});
                ViewModelLocator.GeneralMain.Navigate(PageIndex.PageListComparison,
                    new ListComparisonPageNavigationArgs {CompareWith = CurrentData.User});
            }));

        private ICommand _navigateConversationCommand;

        public ICommand NavigateConversationCommand
            => _navigateConversationCommand ?? (_navigateConversationCommand = new RelayCommand<MalComment>(comment =>
            {
                ViewModelLocator.GeneralMain.Navigate(PageIndex.PageMessageDetails,
                    new MalMessageDetailsNavArgs {WorkMode = MessageDetailsWorkMode.ProfileComments, Arg = comment});
            }));

        private bool _refreshingComments;
        private ICommand _refreshCommentsCommand;

        public ICommand RefreshCommentsCommand
            => _refreshCommentsCommand ?? (_refreshCommentsCommand = new RelayCommand(async () =>
            {
                try
                {
                    if (_refreshingComments)
                        return;
                    LoadingCommentsVisiblity = true;
                    _refreshingComments = true;
                    await CurrentData.UpdateComments();
                    MalComments = new ObservableCollection<MalComment>(CurrentData.Comments);
                }
                catch (Exception)
                {
                    ResourceLocator.SnackbarProvider.ShowText("Failed to load comments.");
                }
                finally
                {
                    // Both stayed latched on failure, so the spinner never went away
                    // and no further comment refresh could ever run.
                    _refreshingComments = false;
                    LoadingCommentsVisiblity = false;
                }

            }));
    }
}
