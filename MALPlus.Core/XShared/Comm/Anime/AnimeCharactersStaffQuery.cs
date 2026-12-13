using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Text.Json;
using HtmlAgilityPack;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimeStaffData
    {
        public List<AnimeCharacterStaffModel> AnimeCharacterPairs { get; set; } = new List<AnimeCharacterStaffModel>();
        public List<AnimeStaffPerson> AnimeStaff { get; set; } = new List<AnimeStaffPerson>();
    }

    public class AnimeCharactersStaffQuery : Query
    {
        /// <summary>
    /// The characters/staff tab used to pull the entire cast and render it through a
    /// BindableLayout, which is not virtualised: every row and every nested voice actor
    /// row became a real view in one layout pass. On a long series that was hundreds of
    /// views and the tab ANRed the app.
    ///
    /// The bound is not about rendering any more. The page paints a chunk at a time and grows
    /// the list as the user scrolls, and the list height tracks the painted count, so a long
    /// list no longer means a tall viewport full of realised rows - that was the real cause of
    /// the 3000ms frames and the ANR. One Piece has 1481 characters and 542 staff in the API
    /// and the old cap of 60 threw away 96% of them, so the cap is now the browse budget: past
    /// this the API payload stops growing, and everything below it is reachable by scrolling.
    /// </summary>
    public const int MaxCharacterPairs = 200;
    public const int MaxStaff = 200;
    public const int MaxRelevantCharacters = 20;
    public const int MaxRelevantStaff = 15;

        public static string BuildTenraiCharactersEndpoint(int id, bool anime = true, string role = null, int? minFavorites = null)
        {
            var resource = anime ? $"anime/{id}/characters" : $"manga/{id}/characters";
            var query = new List<string>();
            if (!string.IsNullOrWhiteSpace(role))
                query.Add($"role={Uri.EscapeDataString(role.Trim().ToLowerInvariant())}");
            if (minFavorites.HasValue && minFavorites.Value > 0)
                query.Add($"min_favorites={minFavorites.Value}");
            return query.Count > 0 ? $"{resource}?{string.Join("&", query)}" : resource;
        }

        private readonly int _animeId;
        private readonly bool _animeMode;

        public AnimeCharactersStaffQuery(int id, bool anime = true)
        {
            Request =
                new Uri(
                    
                        $"https://myanimelist.net/{(anime ? "anime" : "manga")}/{id}/whatever/characters");
            _animeId = id;
            _animeMode = anime;
        }

    public async Task<AnimeStaffData> GetCharStaffData(bool force = false, int? minFavorites = null, bool relevantOnly = false)
    {
        if (!_animeMode)
            throw new InvalidOperationException("Umm you said it's going to be manga...");
        var cacheKey = relevantOnly
            ? $"staff_rel_v2_{_animeId}"
            : (minFavorites.HasValue && minFavorites.Value > 0 ? $"staff_fav{minFavorites.Value}_v1_{_animeId}" : $"staff_v12_{_animeId}");
        var output = force
            ? new AnimeStaffData()
            : await DataCache.RetrieveData<AnimeStaffData>(cacheKey, "AnimeDetails", 7) ??
                  new AnimeStaffData();
        if (HasData(output) && !force) return output;

        AnimeStaffData structured = null;
        try
        {
            var effectiveMinFav = relevantOnly && !minFavorites.HasValue ? 1 : minFavorites;
            structured = await GetCharStaffDataStructuredAsync(effectiveMinFav, relevantOnly);
            if ((structured?.AnimeCharacterPairs?.Count ?? 0) == 0 && effectiveMinFav.HasValue && effectiveMinFav.Value > 0)
                structured = await GetCharStaffDataStructuredAsync(null, relevantOnly);
        }
        catch (Exception)
        {
        }

        // Skip slow multi-MB MAL HTML scraping on initial relevant-only load when Tenrai already returned data.
        var needsHtml = structured == null || !HasData(structured) ||
                        (!relevantOnly && structured.AnimeCharacterPairs.Any(p => p.AnimeStaffPerson.IsUnknown || string.IsNullOrEmpty(p.AnimeStaffPerson.Name)));

        if (needsHtml)
        {
            try
            {
                var htmlResult = await GetCharStaffDataHtml(new AnimeStaffData());
                if (structured != null && HasData(structured))
                {
                    if (htmlResult?.AnimeCharacterPairs?.Count > 0)
                    {
                        var htmlPairsMap = new Dictionary<string, AnimeCharacterStaffModel>();
                        foreach (var hp in htmlResult.AnimeCharacterPairs)
                        {
                            if (!string.IsNullOrEmpty(hp.AnimeCharacter?.Id))
                                htmlPairsMap[hp.AnimeCharacter.Id] = hp;
                        }

                        foreach (var pair in structured.AnimeCharacterPairs)
                        {
                            if ((pair.AnimeStaffPerson.IsUnknown || string.IsNullOrEmpty(pair.AnimeStaffPerson.Name)) &&
                                !string.IsNullOrEmpty(pair.AnimeCharacter?.Id) &&
                                htmlPairsMap.TryGetValue(pair.AnimeCharacter.Id, out var htmlPair) &&
                                !htmlPair.AnimeStaffPerson.IsUnknown &&
                                !string.IsNullOrEmpty(htmlPair.AnimeStaffPerson.Name))
                            {
                                pair.AnimeStaffPerson = htmlPair.AnimeStaffPerson;
                                if (htmlPair.VoiceActors?.Count > 0)
                                {
                                    pair.VoiceActors.Clear();
                                    pair.VoiceActors.AddRange(htmlPair.VoiceActors);
                                }
                            }
                        }
                    }

                    await DataCache.SaveData(structured, cacheKey, "AnimeDetails");
                    return structured;
                }
                else if (HasData(htmlResult))
                {
                    await DataCache.SaveData(htmlResult, cacheKey, "AnimeDetails");
                    return htmlResult;
                }
            }
            catch (Exception)
            {
            }
        }

        if (HasData(structured))
        {
            await DataCache.SaveData(structured, cacheKey, "AnimeDetails");
            return structured;
        }

        return output;
    }

        private async Task<AnimeStaffData> GetCharStaffDataStructuredAsync(int? minFavorites = null, bool relevantOnly = false)
        {
            var output = new AnimeStaffData();
            var charCap = relevantOnly ? MaxRelevantCharacters : MaxCharacterPairs;
            var staffCap = relevantOnly ? MaxRelevantStaff : MaxStaff;

            var charsData = await TenraiClient.GetDataArrayAsync(
                BuildTenraiCharactersEndpoint(_animeId, anime: true, minFavorites: minFavorites));
            if (charsData.ValueKind != JsonValueKind.Array)
                return null;
            var allPairs = new List<AnimeCharacterStaffModel>();
            foreach (var entry in EnumerateArray(charsData))
            {
                try
                {
                    var pair = new AnimeCharacterStaffModel();

                    var charObj = pair.AnimeCharacter;
                    charObj.Id = GetNestedString(entry, "character", "mal_id");
                    charObj.Name = NormalizePersonName(GetNestedString(entry, "character", "name"));
                    // Prefer the thumbnail variants: the tab shows 60 characters plus a
                    // seiyuu avatar each, and CleanImage strips the /r/WxH/ segment, so the
                    // plain image_url is the full resolution original of every single one.
                    var charImg = GetBestImage(entry, "character");
                    if (!string.IsNullOrEmpty(charImg))
                        charObj.ImgUrl = charImg;
                    charObj.FromAnime = true;
                    charObj.ShowId = _animeId.ToString();
                    charObj.Role = GetString(entry, "role");
                    charObj.Favorites = GetInt(entry, "favorites");
                    charObj.Notes = BuildRoleNotes(charObj.Role, charObj.Favorites);

                    var japanese = GetJapaneseVoiceActor(entry);
                    if (japanese != null)
                    {
                        pair.AnimeStaffPerson = japanese;
                        pair.VoiceActors.Add(japanese);
                    }
                    else
                    {
                        // 170 of One Piece's 1481 characters have no voice actor at all.
                        // Saying so is honest; inventing an "Unknown" person was not.
                        pair.AnimeStaffPerson.Name = string.Empty;
                        pair.AnimeStaffPerson.IsUnknown = true;
                    }

                    allPairs.Add(pair);
                }
                catch (Exception)
                {
                }
            }

            output.AnimeCharacterPairs = allPairs
                .OrderBy(p => p.AnimeCharacter.Role == "Main" ? 0 : (p.AnimeCharacter.Role == "Supporting" ? 1 : 2))
                .ThenByDescending(p => p.AnimeCharacter.Favorites)
                .Take(charCap)
                .ToList();

            var staffData = await TenraiClient.GetDataArrayAsync($"anime/{_animeId}/staff");
            if (staffData.ValueKind != JsonValueKind.Array)
                return null;
            var allStaff = new List<AnimeStaffPerson>();
            foreach (var entry in EnumerateArray(staffData))
            {
                try
                {
                    var person = new AnimeStaffPerson();
                    person.Id = GetNestedString(entry, "person", "mal_id");
                    person.Name = NormalizePersonName(GetNestedString(entry, "person", "name"));

                    var img = GetBestImage(entry, "person");
                    if (!string.IsNullOrEmpty(img))
                        person.ImgUrl = img;

                    var positions = new List<string>();
                    if (entry.TryGetProperty("positions", out var posArr) && posArr.ValueKind == JsonValueKind.Array)
                        foreach (var pos in posArr.EnumerateArray())
                        {
                            var clean = CleanPosition(pos.GetString());
                            if (!string.IsNullOrEmpty(clean))
                                positions.Add(clean);
                        }
                    if (positions.Count > 0)
                        person.PrimaryPosition = positions.OrderBy(GetSinglePositionPriority).First();
                    person.ExtraPositions = Math.Max(0, positions.Count - 1);
                    // Keep the whole list. The row used to collapse this to "first +2", which
                    // hid what the other roles actually were, and the row now has the space to
                    // show them over two lines.
                    person.Positions = positions;
                    person.Notes = person.ExtraPositions > 0
                        ? $"{person.PrimaryPosition} +{person.ExtraPositions}"
                        : person.PrimaryPosition;

                    if (!string.IsNullOrEmpty(person.Name))
                        allStaff.Add(person);
                }
                catch (Exception)
                {
                }
            }

            output.AnimeStaff = allStaff
                .OrderBy(GetStaffPriority)
                .Take(staffCap)
                .ToList();

            return HasData(output) ? output : null;
        }

        private static int GetSinglePositionPriority(string pos)
        {
            if (string.IsNullOrEmpty(pos)) return 99;
            var p = pos.ToLowerInvariant();
            // 1. Original Creator / Author / Story
            if (p.Contains("original creator") || p.Contains("author") || p.Contains("original story") || p == "creator")
                return 1;
            // 2. Main Director / Series Director (exclude ADR, Photography, Episode, Sound, Art, Animation, Assistant)
            if (p.Contains("director") && !p.Contains("adr") && !p.Contains("photography") && !p.Contains("episode") && !p.Contains("sound") && !p.Contains("art") && !p.Contains("animation") && !p.Contains("assistant") && !p.Contains("casting"))
                return 2;
            // 3. Series Composition
            if (p.Contains("series composition"))
                return 3;
            // 4. Character Design
            if (p.Contains("character design"))
                return 4;
            // 5. Music / Composer / Sound Director
            if (p.Contains("music") || p.Contains("composer") || p.Contains("sound director"))
                return 5;
            // 6. Script / Screenplay
            if (p.Contains("script") || p.Contains("screenplay"))
                return 6;
            // 7. Chief Animation Director / Art Director
            if (p.Contains("chief animation director") || p.Contains("art director"))
                return 7;
            // 8. Producer
            if (p.Contains("producer") && !p.Contains("assistant") && !p.Contains("line") && !p.Contains("sound") && !p.Contains("music"))
                return 8;
            // 9. Episode Director / Storyboard
            if (p.Contains("episode director") || p.Contains("storyboard"))
                return 9;
            // 10. Photography / ADR / Animation / Technical
            if (p.Contains("photography") || p.Contains("adr") || p.Contains("animation"))
                return 10;
            return 11;
        }

        private static int GetStaffPriority(AnimeStaffPerson person)
        {
            if (person.Positions == null || person.Positions.Count == 0)
                return 99;
            int min = 99;
            foreach (var pos in person.Positions)
            {
                min = Math.Min(min, GetSinglePositionPriority(pos));
            }
            return min;
        }

        public async Task<AnimeStaffData> GetMangaCharStaffData(bool force = false, int? minFavorites = null, bool relevantOnly = false)
        {
            if (_animeMode)
                throw new InvalidOperationException("You fed constructor with anime, remember?");

            var cacheKey = relevantOnly
                ? $"staff_rel_v5_{_animeId}"
                : (minFavorites.HasValue && minFavorites.Value > 0 ? $"staff_fav{minFavorites.Value}_v5_{_animeId}" : $"staff_v5_{_animeId}");
            var cached = force
                ? null
                : await DataCache.RetrieveData<AnimeStaffData>(cacheKey, "MangaDetails", 7).ConfigureAwait(false);
            if (cached != null && (cached.AnimeCharacterPairs?.Count ?? 0) > 0)
                return cached;

            var output = new AnimeStaffData();
            var charCap = relevantOnly ? MaxRelevantCharacters : MaxCharacterPairs;
            try
            {
                var effectiveMinFav = relevantOnly && !minFavorites.HasValue ? 1 : minFavorites;
                var charsData = await TenraiClient.GetDataArrayAsync(
                    BuildTenraiCharactersEndpoint(_animeId, anime: false, minFavorites: effectiveMinFav)).ConfigureAwait(false);
                if (charsData.ValueKind != JsonValueKind.Array || (charsData.GetArrayLength() == 0 && effectiveMinFav.HasValue && effectiveMinFav.Value > 0))
                    charsData = await TenraiClient.GetDataArrayAsync(
                        BuildTenraiCharactersEndpoint(_animeId, anime: false)).ConfigureAwait(false);
                if (charsData.ValueKind != JsonValueKind.Array)
                    return output;
                var allMangaPairs = new List<AnimeCharacterStaffModel>();
                foreach (var entry in EnumerateArray(charsData))
                {
                    try
                    {
                        var pair = new AnimeCharacterStaffModel();
                        var charObj = pair.AnimeCharacter;
                        charObj.Id = GetNestedString(entry, "character", "mal_id");
                        charObj.Name = NormalizePersonName(GetNestedString(entry, "character", "name"));
                        var img = GetBestImage(entry, "character");
                        if (!string.IsNullOrEmpty(img))
                            charObj.ImgUrl = img;
                        charObj.FromAnime = false;
                        charObj.ShowId = _animeId.ToString();
                        charObj.Role = GetString(entry, "role");
                        charObj.Favorites = GetInt(entry, "favorites");
                        charObj.Notes = BuildRoleNotes(charObj.Role, charObj.Favorites);

                        pair.AnimeStaffPerson.Name = string.Empty;
                        pair.AnimeStaffPerson.IsUnknown = true;

                        allMangaPairs.Add(pair);
                    }
                    catch (Exception)
                    {
                        //
                    }
                }

                output.AnimeCharacterPairs = allMangaPairs
                    .OrderBy(p => p.AnimeCharacter.Role == "Main" ? 0 : (p.AnimeCharacter.Role == "Supporting" ? 1 : 2))
                    .ThenByDescending(p => p.AnimeCharacter.Favorites)
                    .Take(charCap)
                    .ToList();
            }
            catch (Exception)
            {
                //
            }

            if (output.AnimeCharacterPairs.Count > 0)
                await DataCache.SaveData(output, cacheKey, "MangaDetails").ConfigureAwait(false);
            return output;
        }

        /// <summary>
        /// MyAnimeList, and therefore Tenrai, write people as "Last, First" ("Endou,
        /// Tetsuya", "Haruno, Sakura"). The old code just removed the comma, which printed
        /// them upside down. Flip them so they read the way MAL's own person page does.
        /// </summary>
        private static string NormalizePersonName(string raw)
        {
            var name = WebUtility.HtmlDecode(raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(name))
                return string.Empty;
            var comma = name.IndexOf(',');
            if (comma <= 0 || comma >= name.Length - 1)
                return name.Replace(",", " ").Trim();
            var last = name.Substring(0, comma).Trim();
            var first = name.Substring(comma + 1).Trim();
            if (string.IsNullOrEmpty(last) || string.IsNullOrEmpty(first))
                return name.Replace(",", " ").Trim();
            return $"{first} {last}";
        }

        /// <summary>
        /// Picks the image for a 64x88 row. It used to prefer the "t" thumbnail, which was
        /// the right call when every row was realised at once, but at 64x88 those look soft
        /// and the list is virtualised now, so six visible rows can afford the full image.
        /// WebP first because it is the same picture in fewer bytes.
        /// </summary>
        private static string GetBestImage(JsonElement entry, string owner)
        {
            var full = CleanImage(GetNestedString(entry, owner, "images", "webp", "image_url"));
            if (!string.IsNullOrEmpty(full))
                return full;
            full = CleanImage(GetNestedString(entry, owner, "images", "jpg", "image_url"));
            if (!string.IsNullOrEmpty(full))
                return full;
            return CleanImage(GetNestedString(entry, owner, "images", "jpg", "small_image_url"));
        }

        /// <summary>
        /// Picks the tiny variant, for the 26x26 seiyuu avatar on a character row. That one went
        /// through GetBestImage and pulled the 225x320 original for every voice actor, so a sixty
        /// row character list decoded sixty full size bitmaps on the UI thread to draw circles
        /// barely bigger than a favicon. Falls back to GetBestImage when the payload has no small
        /// variant, so an image is never lost.
        /// </summary>
        private static string GetSmallImage(JsonElement entry, string owner)
        {
            var small = CleanImage(GetNestedString(entry, owner, "images", "webp", "small_image_url"));
            if (!string.IsNullOrEmpty(small))
                return small;
            small = CleanImage(GetNestedString(entry, owner, "images", "jpg", "small_image_url"));
            if (!string.IsNullOrEmpty(small))
                return small;
            return GetBestImage(entry, owner);
        }

        /// <summary>
        /// Tenrai stuffs the episodes into the position text, e.g.
        /// "Storyboard (eps 376, 379, 381)". The episode list is noise on a row that shows
        /// the role, so it goes.
        /// </summary>
        private static string CleanPosition(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;
            var value = Regex.Replace(raw, @"\s*\(eps[^)]*\)", string.Empty, RegexOptions.IgnoreCase);
            return WebUtility.HtmlDecode(value).Trim();
        }

        /// <summary>
        /// The Japanese seiyuu and nobody else. A single anime character can carry up to 32
        /// voice actors across ten languages, and the language can even repeat for the same
        /// character, so the first "Japanese" entry is the one and only one we keep.
        /// </summary>
        private static AnimeStaffPerson GetJapaneseVoiceActor(JsonElement entry)
        {
            if (!entry.TryGetProperty("voice_actors", out var voices) || voices.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var voice in voices.EnumerateArray())
            {
                try
                {
                    if (!string.Equals(GetString(voice, "language"), "Japanese", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var name = NormalizePersonName(GetNestedString(voice, "person", "name"));
                    if (string.IsNullOrEmpty(name))
                        continue;
                    var actor = new AnimeStaffPerson
                    {
                        Id = GetNestedString(voice, "person", "mal_id"),
                        Name = name,
                        ImgUrl = GetSmallImage(voice, "person"),
                        Favorites = GetInt(voice, "person", "favorites"),
                        Language = "Japanese"
                    };
                    actor.Notes = actor.Favorites > 0 ? $"{actor.Favorites:N0} favorites" : "Japanese";
                    return actor;
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        private static string BuildRoleNotes(string role, int favorites)
        {
            var notes = role ?? "";
            if (favorites > 0)
                notes = string.IsNullOrEmpty(notes) ? $"{favorites:N0} favorites" : $"{notes} Ã‚Â· {favorites:N0} favorites";
            return notes;
        }

        private static bool HasData(AnimeStaffData data)
        {
            return data != null &&
                   ((data.AnimeCharacterPairs?.Count ?? 0) > 0 || (data.AnimeStaff?.Count ?? 0) > 0);
        }

        private static IEnumerable<JsonElement> EnumerateArray(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Array)
                yield break;
            foreach (var item in el.EnumerateArray())
                yield return item.Clone();
        }

        private static string CleanImage(string url)
        {
            if (string.IsNullOrEmpty(url))
                return url;
            url = Regex.Replace(url, @"\/r\/\d+x\d+", "");
            var queryIndex = url.IndexOf('?');
            return queryIndex > 0 ? url.Substring(0, queryIndex) : url;
        }

        private static string GetString(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var p))
                return "";
            if (p.ValueKind == JsonValueKind.String)
                return p.GetString();
            if (p.ValueKind == JsonValueKind.Number)
                return p.GetRawText();
            return "";
        }

        private static int GetInt(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

        private static int GetInt(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
                if (!el.TryGetProperty(prop, out el))
                    return 0;
            return GetInt(el, props.Last());
        }

        private static string GetNestedString(JsonElement el, params string[] props)
        {
            foreach (var prop in props.Take(props.Length - 1))
                if (!el.TryGetProperty(prop, out el))
                    return "";
            return GetString(el, props.Last());
        }

        private async Task<AnimeStaffData> GetCharStaffDataHtml(AnimeStaffData output)
        {
            output ??= new AnimeStaffData();
            output.AnimeCharacterPairs ??= new List<AnimeCharacterStaffModel>();
            output.AnimeStaff ??= new List<AnimeStaffPerson>();
            var raw = await GetRequestResponse();
            if (string.IsNullOrEmpty(raw))
                return output;

            // HtmlAgilityPack plus the Descendants() walks below are pure CPU and they used
            // to run on the UI thread, because the await resumed on the main sync context.
            // On the long series pages that was several seconds of frozen main thread.
            await Task.Run(() => ParseCharStaffHtml(raw, output, _animeId, _animeMode));
            return output;
        }

        private static void ParseCharStaffHtml(string raw, AnimeStaffData output, int animeId, bool animeMode)
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(raw);

            try
            {
                var mainContainer = doc.FirstOfDescendantsWithClassContaining("div", "js-scrollfix-bottom-rel");
                List<HtmlNode> charTables = new List<HtmlNode>();
                List<HtmlNode> staffTables = new List<HtmlNode>();
                foreach (var node in mainContainer.Descendants("table"))
                {
                    try
                    {
                        if (node.Name == "table")
                        {
                            var tdCount = node.Descendants("td").Count();
                            if (tdCount >= 3)
                            {
                                charTables.Add(node);
                            }
                            else if (tdCount == 2)
                            {
                                staffTables.Add(node);
                            }

                        }
                    }
                    catch (Exception)
                    {

                    }

                }
                foreach (var table in charTables)
                {
                    try
                    {
                        if (table.Attributes["class"].Value == "js-anime-character-va")
                            continue;

                        var current = new AnimeCharacterStaffModel();

                        var imgs = table.Descendants("img").ToList();
                        var infos = table.Descendants("td").ToList(); //2nd is character 4th is person

                        //character
                        var img = imgs[0].Attributes["data-src"].Value;
                        if (!img.Contains("questionmark"))
                        {
                            img = Regex.Replace(img,@"\/r\/\d+x\d+", "");
                            current.AnimeCharacter.ImgUrl = CleanImage(img);
                        }

                        current.AnimeCharacter.FromAnime = animeMode;
                        current.AnimeCharacter.ShowId = animeId.ToString();
                        current.AnimeCharacter.Name =
                            WebUtility.HtmlDecode(imgs[0].Attributes["alt"].Value.Replace(",", ""));

                        current.AnimeCharacter.Id = infos[1].Descendants("a").First().Attributes["href"].Value.Split('/')[4];

                        var pads = infos[1].WhereOfDescendantsWithClass("div", "spaceit_pad").ToList();


                        if(pads.Count > 1)
                            current.AnimeCharacter.Notes = WebUtility.HtmlDecode(pads[1].InnerText.Replace("\n","").Trim());
                        //if (pads.Count > 2)
                        //    current.AnimeCharacter.Notes += "," + WebUtility.HtmlDecode(pads[2].InnerText.Replace("\n", "").Trim());

                        //voiceactor
                        try
                        {
                            var vaTable = table.Descendants("table")
                                .FirstOrDefault(t => t.GetAttributeValue("class", "").Contains("js-anime-character-va"));

                            if (vaTable != null)
                            {
                                foreach (var tr in vaTable.Descendants("tr"))
                                {
                                    try
                                    {
                                        var a = tr.Descendants("a")
                                            .FirstOrDefault(link => link.GetAttributeValue("href", "").Contains("/people/"));
                                        if (a == null) continue;

                                        var vaId = a.GetAttributeValue("href", "").Split('/')[4];
                                        var vaName = WebUtility.HtmlDecode(a.InnerText.Trim().Replace(",", ""));
                                        var vaImgNode = tr.Descendants("img").FirstOrDefault();
                                        var vaImg = vaImgNode?.GetAttributeValue("data-src", null)
                                                    ?? vaImgNode?.GetAttributeValue("src", null) ?? "";
                                        if (!string.IsNullOrEmpty(vaImg) && !vaImg.Contains("questionmark"))
                                        {
                                            vaImg = Regex.Replace(vaImg, @"\/r\/\d+x\d+", "");
                                            vaImg = CleanImage(vaImg);
                                        }

                                        var langEl = tr.Descendants("div")
                                            .FirstOrDefault(d => d.GetAttributeValue("class", "").Contains("js-anime-character-language"))
                                            ?? tr.Descendants("small").FirstOrDefault();
                                        var vaLang = langEl != null ? WebUtility.HtmlDecode(langEl.InnerText.Trim()) : "";
                                        if (string.IsNullOrEmpty(vaLang) && current.VoiceActors.Count == 0)
                                            vaLang = "Japanese";

                                        var actor = new AnimeStaffPerson
                                        {
                                            Id = vaId,
                                            Name = vaName,
                                            ImgUrl = vaImg,
                                            Language = vaLang,
                                            Notes = vaLang
                                        };

                                        current.VoiceActors.Add(actor);

                                        if (string.Equals(vaLang, "Japanese", StringComparison.OrdinalIgnoreCase) ||
                                            current.AnimeStaffPerson.IsUnknown || string.IsNullOrEmpty(current.AnimeStaffPerson.Name))
                                        {
                                            current.AnimeStaffPerson = actor;
                                            current.AnimeStaffPerson.IsUnknown = false;
                                        }
                                    }
                                    catch
                                    {
                                    }
                                }
                            }
                            else if (imgs.Count > 1 && infos.Count > 3)
                            {
                                img = imgs[1].Attributes["data-src"].Value;
                                if (!img.Contains("questionmark"))
                                {
                                    img = Regex.Replace(img, @"\/r\/\d+x\d+", "");
                                    current.AnimeStaffPerson.ImgUrl = CleanImage(img);
                                }
                                current.AnimeStaffPerson.Name = WebUtility.HtmlDecode(imgs[1].Attributes["alt"].Value.Replace(",", ""));

                                var padss = infos[3].WhereOfDescendantsWithClass("div", "spaceit_pad").ToList();
                                if (padss.Count > 0 && padss[0].ChildNodes.Count > 1)
                                {
                                    current.AnimeStaffPerson.Id = padss[0].ChildNodes[1].Attributes["href"].Value.Split('/')[4];
                                    if (padss.Count > 1)
                                        current.AnimeStaffPerson.Notes = WebUtility.HtmlDecode(padss[1].InnerText.Replace("\n", "").Trim());
                                    current.VoiceActors.Add(current.AnimeStaffPerson);
                                }
                            }
                        }
                        catch (Exception)
                        {
                        }

                        if (string.IsNullOrEmpty(current.AnimeStaffPerson.Name))
                        {
                            current.AnimeStaffPerson.Name = string.Empty;
                            current.AnimeStaffPerson.IsUnknown = true;
                        }

                        output.AnimeCharacterPairs.Add(current);
                        if (output.AnimeCharacterPairs.Count >= MaxCharacterPairs)
                            break;
                    }
                    catch (Exception)
                    {
                        //oddities
                    }

                }
                foreach (var staffRow in staffTables)
                {
                    try
                    {
                        var current = new AnimeStaffPerson();
                        var imgs = staffRow.Descendants("img").ToList();
                        var info = staffRow.Descendants("td").Last(); //we want last

                        var img = imgs[0].Attributes["data-src"].Value;
                        if (!img.Contains("questionmark"))
                        {
                            img = Regex.Replace(img, @"\/r\/\d+x\d+", "");
                            current.ImgUrl = CleanImage(img);
                        }
                        var link = info.Descendants("a").First();
                        current.Name = WebUtility.HtmlDecode(link.InnerText.Trim().Replace(",", ""));
                        current.Id = link.Attributes["href"].Value.Split('/')[4];
                        current.Notes = staffRow.FirstOfDescendantsWithClass("div", "spaceit_pad").InnerText.Trim();

                        if(string.IsNullOrEmpty(current.Name))
                            continue;

                        output.AnimeStaff.Add(current);
                        if (output.AnimeStaff.Count >= MaxStaff)
                            break;
                    }
                    catch (Exception)
                    {
                        //what can I say?
                    }
                }
            }
            catch (Exception)
            {
                //mysteries of html
            }
        }

    }
}





