using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class AnimeThemesMatchingTests
{
    private static AnimeThemesHelper.ThemeVideo Video(
        string type, int sequence, string song, string url, string ranges = null, long size = 0, int resolution = 0) =>
        new()
        {
            Type = type,
            Sequence = sequence,
            SongTitle = song,
            Url = url,
            Size = size,
            Resolution = resolution,
            Episodes = ranges == null
                ? new List<AnimeThemesHelper.EpisodeRange>()
                : AnimeThemesHelper.ParseEpisodeRanges(ranges)
        };

    [Theory]
    [InlineData("1163", 1163, 1163)]
    [InlineData("1123-1138", 1123, 1138)]
    [InlineData("10-5", 5, 10)] // swapped bounds are normalised
    public void ParseEpisodeRanges_Single(string raw, int from, int to)
    {
        var ranges = AnimeThemesHelper.ParseEpisodeRanges(raw);
        var range = Assert.Single(ranges);
        Assert.Equal(from, range.From);
        Assert.Equal(to, range.To);
    }

    [Fact]
    public void ParseEpisodeRanges_OpenEndedAndMultiple()
    {
        var ranges = AnimeThemesHelper.ParseEpisodeRanges("1157-1162, 1164-");
        Assert.Equal(2, ranges.Count);
        Assert.Equal((1157, 1162), (ranges[0].From, ranges[0].To));
        Assert.Equal((1164, 1164 + 5000), (ranges[1].From, ranges[1].To));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ParseEpisodeRanges_Empty(string raw)
    {
        Assert.Empty(AnimeThemesHelper.ParseEpisodeRanges(raw));
    }

    [Theory]
    [InlineData("28: \"Never Was Alone\" by Maki Otsuki (eps 1163)", 1163, 1163)]
    [InlineData("1: \"X\" by Y (eps 1-25)", 1, 25)]
    [InlineData("1: \"X\" by Y (eps 1139-)", 1139, 6139)]
    public void ExtractEpisodeRanges_FromTenraiLine(string text, int from, int to)
    {
        var ranges = AnimeThemesHelper.ExtractEpisodeRanges(text);
        var range = Assert.Single(ranges);
        Assert.Equal((from, to), (range.From, range.To));
    }

    [Theory]
    [InlineData("no episodes here")]
    [InlineData(null)]
    public void ExtractEpisodeRanges_None(string text)
    {
        Assert.Empty(AnimeThemesHelper.ExtractEpisodeRanges(text));
    }

    [Fact]
    public void RangesOverlap_InclusiveBounds()
    {
        var a = AnimeThemesHelper.ParseEpisodeRanges("1-25");
        var touching = AnimeThemesHelper.ParseEpisodeRanges("25-30");
        var disjoint = AnimeThemesHelper.ParseEpisodeRanges("26-30");
        Assert.True(AnimeThemesHelper.RangesOverlap(a, touching));
        Assert.False(AnimeThemesHelper.RangesOverlap(a, disjoint));
        Assert.False(AnimeThemesHelper.RangesOverlap(a, null));
        Assert.False(AnimeThemesHelper.RangesOverlap(null, a));
    }

    [Theory]
    [InlineData("Tensei Shitara Ken Deshita 2nd Season", "tenseishitarakendeshita2ndseason")]
    [InlineData("86 - Eighty Six", "86eightysix")]
    [InlineData("Re:Zero", "rezero")]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void NormalizeForMatch_Cases(string input, string expected)
    {
        Assert.Equal(expected, AnimeThemesHelper.NormalizeForMatch(input));
    }

    [Theory]
    [InlineData("3: \"X\" by Y (eps 1-25)", 3)]
    [InlineData("OP1", 1)]
    [InlineData(null, 1)]
    public void ParseSequence_Cases(string text, int expected)
    {
        Assert.Equal(expected, AnimeThemesHelper.ParseSequence(text));
    }

    [Fact]
    public void ExtractOpEdSong_FromTenraiLine()
    {
        Assert.Equal("Sparkle",
            AnimeThemesHelper.ExtractOpEdSong("1: \"Sparkle\" by RADWIMPS (Japanese) (eps 1-6)"));
    }

    [Fact]
    public void BuildOpEdSearchQuery_SongPlusArtist()
    {
        Assert.Equal("Sparkle RADWIMPS",
            AnimeThemesHelper.BuildOpEdSearchQuery("1: \"Sparkle\" by RADWIMPS (eps 1-6)"));
    }

    [Fact]
    public void FindMatch_SingleEpisodeOverlapWinsRegardlessOfTitle()
    {
        // The One Piece case from the matcher docs: sources disagree on the title
        // entirely, but the episode coverage is identical.
        var videos = new List<AnimeThemesHelper.ThemeVideo>
        {
            Video("OP", 1, "Totally Different Title", "u-match", "1163"),
            Video("OP", 1, "Ignored Song", "u-other", "1-10")
        };
        var match = AnimeThemesHelper.FindMatch(
            videos, isOp: true, sequence: 1,
            songQuery: "Ignored Song Someone", songName: "Ignored Song",
            opEdText: "1: \"Ignored Song\" by Someone (eps 1163)");
        Assert.NotNull(match);
        Assert.Equal("u-match", match.Url);
    }

    [Fact]
    public void FindMatch_PrefersSmallest720pEncodeOfSameSlot()
    {
        var videos = new List<AnimeThemesHelper.ThemeVideo>
        {
            Video("OP", 1, "Sparkle", "u-1080", "1-25", size: 50_000_000, resolution: 1080),
            Video("OP", 1, "Sparkle", "u-720-big", "1-25", size: 30_000_000, resolution: 720),
            Video("OP", 1, "Sparkle", "u-720-small", "1-25", size: 16_800_000, resolution: 720)
        };
        var match = AnimeThemesHelper.FindMatch(
            videos, isOp: true, sequence: 1,
            songQuery: "Sparkle RADWIMPS", songName: "Sparkle",
            opEdText: "1: \"Sparkle\" by RADWIMPS (eps 1-25)");
        Assert.NotNull(match);
        Assert.Equal("u-720-small", match.Url);
    }

    [Fact]
    public void FindMatch_FallsBackToOppositeTypeOnStrongTitleMatch()
    {
        var videos = new List<AnimeThemesHelper.ThemeVideo>
        {
            Video("OP", 1, "Other Song", "u-op", "26-30"),
            Video("ED", 1, "Sparkle", "u-ed", "1-25")
        };
        var match = AnimeThemesHelper.FindMatch(
            videos, isOp: true, sequence: 1,
            songQuery: "Sparkle RADWIMPS", songName: "Sparkle",
            opEdText: "1: \"Sparkle\" by RADWIMPS (eps 1-25)");
        Assert.NotNull(match);
        Assert.Equal("u-ed", match.Url);
    }

    [Fact]
    public void FindMatch_ReturnsNullWhenNothingMatches()
    {
        var videos = new List<AnimeThemesHelper.ThemeVideo>
        {
            Video("OP", 1, "Completely Different Title", "u-op", "1-25")
        };
        var match = AnimeThemesHelper.FindMatch(
            videos, isOp: true, sequence: 1,
            songQuery: "Sparkle RADWIMPS", songName: "Sparkle",
            opEdText: "1: \"Sparkle\" by RADWIMPS");
        Assert.Null(match);
    }
}
