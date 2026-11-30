using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using GalaSoft.MvvmLight;
using GalaSoft.MvvmLight.Command;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Comm.Articles;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{
    public class MalArticlesPageNavigationArgs
    {
        public ArticlePageWorkMode WorkMode { get; set; }
        public int NewsId { get; set; } = -1;
        public PageIndex Source { get; set; } = PageIndex.PageAnimeList;

        public static MalArticlesPageNavigationArgs Articles => new MalArticlesPageNavigationArgs {WorkMode = ArticlePageWorkMode.Articles};
        public static MalArticlesPageNavigationArgs News => new MalArticlesPageNavigationArgs {WorkMode = ArticlePageWorkMode.News};
    }

    public delegate void OpenWebViewRequest(string html,MalNewsUnitModel model);

    public class MalArticlesViewModel : ViewModelBase
    {
        private ObservableCollection<MalNewsUnitModel> _articles = new ObservableCollection<MalNewsUnitModel>();

        /// <summary>
        ///     Observable and mutated in place rather than replaced. A plain List assigned to the
        ///     CollectionView left the rows of the previous feed on screen on Windows: the binding
        ///     updated the item source but the realized rows were never invalidated.
        /// </summary>
        public ObservableCollection<MalNewsUnitModel> Articles
        {
            get { return _articles; }
            set
            {
                _articles = value;
                RaisePropertyChanged(() => Articles);
            }
        }

        public event OpenWebViewRequest OpenWebView;

        private ICommand _loadArticleCommand;

        public ICommand LoadArticleCommand
            => _loadArticleCommand ?? (_loadArticleCommand = new RelayCommand<MalNewsUnitModel>(LoadArticle));

        private bool _webViewVisibility = false;

        public bool WebViewVisibility
        {
            get { return _webViewVisibility; }
            set
            {
                _webViewVisibility = value;
                RaisePropertyChanged(() => WebViewVisibility);
            }
        }

        private bool _articleIndexVisibility = true;

        public bool ArticleIndexVisibility
        {
            get { return _articleIndexVisibility; }
            set
            {
                _articleIndexVisibility = value;
                RaisePropertyChanged(() => ArticleIndexVisibility);
            }
        }

        private bool _loadingVisibility = false;

        public bool LoadingVisibility
        {
            get { return _loadingVisibility; }
            set
            {
                if(_loadingData)
                    return;
                _loadingVisibility = value;

                RaisePropertyChanged(() => LoadingVisibility);
            }
        }

        private double _thumbnailWidth = 150;
        private double _thumbnailHeight = 150;

        public double ThumbnailWidth
        {
            get { return _thumbnailWidth; }
            set
            {
                _thumbnailWidth = value;
                RaisePropertyChanged(() => ThumbnailWidth);
            }
        }

        public double ThumbnailHeight
        {
            get { return _thumbnailHeight; }
            set
            {
                _thumbnailHeight = value;
                RaisePropertyChanged(() => ThumbnailHeight);
            }
        }

        private int _initSeq;
        private bool _loadingData;
        public ArticlePageWorkMode? PrevWorkMode;
        public int CurrentNews = -1;
        private MalNewsUnitModel _pendingArticle;
        public MalNewsUnitModel PendingArticle
        {
            get { return _pendingArticle; }
            set
            {
                _pendingArticle = value;
                RaisePropertyChanged(() => PendingArticle);
            }
        }
        public DateTime PendingArticleAt { get; set; } = DateTime.MinValue;
        public async void Init(MalArticlesPageNavigationArgs args,bool force = false)
        {
            if (args == null) //refresh
            {
                switch (PrevWorkMode)
                {
                    case ArticlePageWorkMode.Articles:
                        args = MalArticlesPageNavigationArgs.Articles;
                        break;
                    case ArticlePageWorkMode.AnnNews:
                        args = new MalArticlesPageNavigationArgs { WorkMode = ArticlePageWorkMode.AnnNews };
                        break;
                    default:
                        args = MalArticlesPageNavigationArgs.News;
                        break;
                }
                force = true;
            }
            var seq = ++_initSeq;
            ArticleIndexVisibility = true;
            WebViewVisibility = false;
            ViewModelLocator.GeneralMain.CurrentStatus =
                args.WorkMode == ArticlePageWorkMode.Articles ? "Articles" :
                args.WorkMode == ArticlePageWorkMode.AnnNews ? "ANN News" : "News";

            if (PrevWorkMode == args.WorkMode && !force && Articles != null && Articles.Count > 0)
            {
                try
                {
                    if (args.NewsId != -1)
                        LoadArticle(Articles[args.NewsId]);
                }
                catch (Exception)
                {
                    //
                }
                return;
            }
            _loadingData = false;
            LoadingVisibility = true;
            _loadingData = true;
            try
            {
                switch (args.WorkMode)
                {
                    case ArticlePageWorkMode.Articles:
                        ThumbnailWidth = ThumbnailHeight = 150;
                        break;
                    case ArticlePageWorkMode.News:
                        ThumbnailWidth = 100;
                        ThumbnailHeight = 150;
                        break;
                    case ArticlePageWorkMode.AnnNews:
                        ThumbnailWidth = 100;
                        ThumbnailHeight = 150;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
                PrevWorkMode = args.WorkMode;

                var data = new List<MalNewsUnitModel>();
                Articles.Clear();

                await Task.Run(async () =>
                {
                    data = args.WorkMode == ArticlePageWorkMode.AnnNews
                        ? await new Comm.Articles.AnnNewsQuery().GetAnnNewsIndex(force)
                        : await new MalArticlesIndexQuery(args.WorkMode).GetArticlesIndex(force);
                });
                if (seq != _initSeq)
                    return;
                if (data != null)
                {
                    foreach (var item in data)
                        Articles.Add(item);
                }
                // Announced as well as mutated: the CollectionView does not always observe the
                // collection itself, and without this the rows of the previous feed stay up.
                RaisePropertyChanged(() => Articles);
                global::System.Diagnostics.Debug.WriteLine(
                    $"MALPLUS articles: mode={args.WorkMode} count={Articles?.Count ?? -1} force={force}");
            }
            catch (Exception ex)
            {
                if (seq != _initSeq)
                    return;
                global::System.Diagnostics.Debug.WriteLine(
                    $"MALPLUS articles FAILED: mode={args.WorkMode} {ex.GetType().Name} {ex.Message}");
                Articles.Clear();
                // Let a later Init retry instead of short-circuiting on _loadingData.
                PrevWorkMode = null;
            }
            finally
            {
                // The flag guards the spinner setter; a superseded load must not leave it stuck
                // on, or later loads can neither show nor hide the indicator.
                _loadingData = false;
                if (seq == _initSeq)
                    LoadingVisibility = false;
            }
        }

        private async void LoadArticle(MalNewsUnitModel data)
        {
            LoadingVisibility = true;
            ArticleIndexVisibility = false;
            // The reader grid is bound to this. It was never assigned anywhere, so
            // tapping an article could never open it.
            PendingArticle = data;
            try
            {
                ViewModelLocator.GeneralMain.CurrentStatus = data.Title;
                CurrentNews = Articles.IndexOf(data);
                string html;
                if (data.Source == "ANN")
                    html = await Comm.Articles.AnnNewsQuery.GetAnnArticleHtml(data.Url, data.Id);
                else
                    html = await new MalArticleQuery(data.Url, data.Title, data.Type).GetArticleHtml();
                if (string.IsNullOrEmpty(html))
                {
                    ArticleIndexVisibility = true;
                    ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                        "Could not load this article. Please try again later.", "Load error");
                    return;
                }
                var themeColor = Settings.SelectedTheme == 1 ? "#d4e4f7" : "#051522";
                var titleHtml = $"<h1 style=\"color:{themeColor};font-family:Inter,sans-serif;font-size:24px;font-weight:700;margin:16px 0 12px 0\">{System.Net.WebUtility.HtmlEncode(data.Title)}</h1>";
                html = titleHtml + html;
                OpenWebView?.Invoke(html, data);
            }
            catch (Exception)
            {
                // Bring the list back: without this the scrim stayed up and the
                // article index was gone with no way out of the page.
                ArticleIndexVisibility = true;
            }
            finally
            {
                LoadingVisibility = false;
            }
        }
    }
}
