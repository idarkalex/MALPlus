using System;
using System.Text.Json;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.XShared.Utils
{
    public static partial class MalLinkParser
    {
        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/\?subboard=\d+")]
        private static partial Regex SubboardRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/\?board=\d+")]
        private static partial Regex BoardRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/\?animeid=\d+")]
        private static partial Regex AnimeForumRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/\?mangaid=\d+")]
        private static partial Regex MangaForumRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/message\/\d+\.*")]
        private static partial Regex ForumMessageRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/forum\/\?topicid=\d+.*")]
        private static partial Regex TopicIdRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/comtocom\.php\?id1=\d+&id2=\d+\|.*")]
        private static partial Regex ComToComRegex();

        [GeneratedRegex(@"https:\/\/myanimelist\.net\/mymessages\.php\?go=read&id=\d+\|.*")]
        private static partial Regex MessageReadRegex();

        [GeneratedRegex(@"^https:\/\/myanimelist\.net\/people/\d+\/.*")]
        private static partial Regex PeopleRegex();

        [GeneratedRegex(@"^https:\/\/myanimelist\.net\/character/\d+\/.*")]
        private static partial Regex CharacterRegex();

        [GeneratedRegex(@"^https:\/\/myanimelist\.net\/anime\/\d+")]
        private static partial Regex AnimePathRegex();

        [GeneratedRegex(@"^https:\/\/myanimelist\.net\/manga\/\d+")]
        private static partial Regex MangaPathRegex();

        public static Tuple<PageIndex, object> GetNavigationParametersForUrl(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
                return null;
            if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                uri = "https://" + uri.Substring("http://".Length);
            if (SubboardRegex().IsMatch(uri))
            {
                var id = uri.Split('=').Last();
                if (id == "1")
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsBoardNavigationArgs(ForumBoards.AnimeSeriesDisc));
                else if (id == "4")
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsBoardNavigationArgs(ForumBoards.MangaSeriesDisc));
            }
            else if (BoardRegex().IsMatch(uri))
            {
                ForumBoards board;
                if (ForumBoards.TryParse(uri.Split('=').Last(), out board))
                {
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsBoardNavigationArgs(board));
                }
            }
            else if (AnimeForumRegex().IsMatch(uri))
            {
                int id;
                if (int.TryParse(uri.Split('=').Last(), out id))
                {
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsBoardNavigationArgs(id, "Anime Series Board", true));
                }
            }
            else if (MangaForumRegex().IsMatch(uri))
            {
                int id;
                if (int.TryParse(uri.Split('=').Last(), out id))
                {
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsBoardNavigationArgs(id, "Manga Series Board", false));
                }
            }
            else if (ForumMessageRegex().IsMatch(uri))
            {
                //https://myanimelist.net/forum/message/49205130?goto=topic
                var parts = uri.Replace("?goto=topic", "").Substring(10).Split('/');
                if (parts.Length > 3 && int.TryParse(parts[3], out var id))
                    return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsTopicNavigationArgs(null, id));
                return null;
            }
            else if (TopicIdRegex().IsMatch(uri))
            {
                bool lastpost = false;
                if (uri.Contains("&goto=lastpost"))
                {
                    lastpost = true;
                    uri = uri.Replace("&goto=lastpost", "");
                }
                var pos = uri.IndexOf('&');
                var id = (pos == -1 ? uri : uri.Substring(0, pos)).Split('=').Last();
                long targetMessage = -1;
                if (uri.Contains('#'))
                {
                    var fragment = uri.Split('#').Last();
                    if (fragment.Length > 3)
                        long.TryParse(fragment.Substring(3), out targetMessage);
                }

                return new Tuple<PageIndex, object>(PageIndex.PageForumIndex,
                    new ForumsTopicNavigationArgs(id,
                        targetMessage == 0 ? (lastpost ? (long?) -1 : null) : targetMessage));
            }
            else if (uri == "https://myanimelist.net/forum/")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, new ForumsNavigationArgs());
            }
            else if (ComToComRegex().IsMatch(uri))
            {
                var split = uri.Split('|');
                uri = split[0];
                var data = string.Join("", split.Skip(1));
                return new Tuple<PageIndex, object>(PageIndex.PageMessageDetails, new MalMessageDetailsNavArgs
                {
                    WorkMode = MessageDetailsWorkMode.ProfileComments,
                    Arg = new MalComment { ComToCom = uri.Split('?').Last() , User = new MalUser { Name = data } }
                });
            }
            else if (MessageReadRegex().IsMatch(uri))
            {
                var split = uri.Split('|');
                var data = string.Join("", split.Skip(1));
                try
                {
                    var msg = JsonSerializer.Deserialize<MalMessageModel>(data, AppJson.Options);
                    if (msg != null)
                        return new Tuple<PageIndex, object>(PageIndex.PageMessageDetails, new MalMessageDetailsNavArgs
                        {
                            WorkMode = MessageDetailsWorkMode.Message,
                            Arg = msg
                        });
                }
                catch { }
                return null;
            }
            else if (PeopleRegex().IsMatch(uri))
            {
                var tokens = uri.Split('/');
                if (tokens.Length >= 2 && int.TryParse(tokens[tokens.Length - 2], out var personId))
                    return new Tuple<PageIndex, object>(PageIndex.PageStaffDetails, new StaffDetailsNaviagtionArgs { Id = personId, ResetNav = true });
                return null;
            }
            else if (CharacterRegex().IsMatch(uri))
            {
                var tokens = uri.Split('/');
                if (tokens.Length >= 2 && int.TryParse(tokens[tokens.Length - 2], out var charId))
                    return new Tuple<PageIndex, object>(PageIndex.PageCharacterDetails,
                        new CharacterDetailsNavigationArgs { Id = charId, ResetNav = true });
                return null;
            }
            else if (uri == "https://myanimelist.net/news")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageNews, MalArticlesPageNavigationArgs.News);
            }
            else if (uri == "https://myanimelist.net/featured")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageArticles, MalArticlesPageNavigationArgs.Articles);
            }
            else if (uri == "https://myanimelist.net/mymessages.php")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageMessanging, null);
            }
            else if (uri == "https://myanimelist.net/forum")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageForumIndex, null);
            }
            else if (uri == "https://myanimelist.net/anime.php")
            {
                return new Tuple<PageIndex, object>(PageIndex.PageSearch, new SearchPageNavigationArgs());
            }


            /////////////////////////////////////////////////////Removed ? from the end

            var paramIndex = uri.IndexOf('?');
            if (paramIndex != -1)
                uri = uri.Substring(0, paramIndex);
            if (AnimePathRegex().IsMatch(uri) || MangaPathRegex().IsMatch(uri))
            {
                var link = uri.Substring(8).Split('/');
                if (link.Length < 3 || !int.TryParse(link[2], out var id)) //we probably don't have name
                    return null;
                return new Tuple<PageIndex, object>(PageIndex.PageAnimeDetails,
                    new AnimeDetailsPageNavigationArgs(id, link.Length == 4 ? link[3].Replace('_', ' ').Trim() : null, null, null)
                    {
                        AnimeMode = link[1] == "anime"
                    });
            }
            if (uri.StartsWith("https://myanimelist.net/profile/", StringComparison.OrdinalIgnoreCase))
            {
                return new Tuple<PageIndex, object>(PageIndex.PageProfile, new ProfilePageNavigationArgs { TargetUser = uri.Split('/').Last() });
            }


            return null;
        }
    }
}
