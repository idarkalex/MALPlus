using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.Misc;

namespace MALPlus.XShared.Utils;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<int, VolatileDataCache>))]
[JsonSerializable(typeof(List<AnimeLibraryItemData>))]
[JsonSerializable(typeof(List<MangaLibraryItemData>))]
[JsonSerializable(typeof(AnimeGeneralDetailsData))]
[JsonSerializable(typeof(ProfileData))]
internal partial class AppJsonContext : JsonSerializerContext
{
}

/// <summary>
///     Shared serializer options for API payloads.
/// </summary>
/// <remarks>
///     Mirrors the leniency the previous serializer gave us on these payloads: case-insensitive property
///     matching, numbers read from strings, and populating read-only collection properties
///     (the same reason <c>MauiDataCache</c> sets PreferredObjectCreationHandling on its own
///     options instance).
/// </remarks>
public static class AppJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(AppJsonContext.Default, new DefaultJsonTypeInfoResolver())
    };
}
