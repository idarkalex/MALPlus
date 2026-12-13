using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MALPlus.Models.Models.MalSpecific
{
    public class MalClubComment
    {
        public MalUser User { get; set; } = new MalUser();
        public string Date { get; set; }
        public string Content { get; set; }
        public string Id { get; set; }
        public List<string> Images { get; set; } = new List<string>();
    }

    /// <summary>One block of a club description in reading order: a text
    /// paragraph or an embedded image, so native surfaces can render
    /// both without an embedded browser.</summary>
    public class ClubDescriptionBlock
    {
        public bool IsImage { get; set; }
        public string Text { get; set; }
        public string ImageUrl { get; set; }
        public bool IsText => !IsImage;
    }

    public class MalClubDetails
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public bool IsPublic { get; set; }
        public string DescriptionHtml { get; set; }
        /// <summary>Plain-text rendering of <see cref="DescriptionHtml"/> for native
        /// surfaces; the HTML itself stays for the MP web page that embeds it.</summary>
        public string DescriptionText { get; set; }
        /// <summary>Text and image blocks of the description in reading order
        /// for native rendering; <see cref="DescriptionText"/> is the same
        /// content with images dropped.</summary>
        public List<ClubDescriptionBlock> DescriptionBlocks { get; set; } = new List<ClubDescriptionBlock>();
        public string ImgUrl { get; set; }
        public bool Joined { get; set; }

        public List<(string user, string role)> Officers { get; set; } = new List<(string user, string role)>();
        public List<MalUser> MembersPeek { get; set; } = new List<MalUser>();
    public int MemberCount { get; set; }
        public List<MalClubComment> RecentComments { get; set; } = new List<MalClubComment>();
        public List<(string title,string id)> AnimeRelations { get; set; } = new List<(string title, string id)>();
        public List<(string title,string id)> MangaRelations { get; set; } = new List<(string title, string id)>();
        public List<(string name,string id)> CharacterRelations { get; set; } = new List<(string name, string id)>();
        public List<(string name,string value)> GeneralInfo { get; set; } = new List<(string name, string value)>();
    }
}
