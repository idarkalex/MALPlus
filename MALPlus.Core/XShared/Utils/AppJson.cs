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
[JsonSerializable(typeof(Dictionary<int, System.DateTime>))]
[JsonSerializable(typeof(Dictionary<int, int>))]
[JsonSerializable(typeof(List<AnimeLibraryItemData>))]
[JsonSerializable(typeof(List<MangaLibraryItemData>))]
[JsonSerializable(typeof(System.Tuple<System.DateTime, List<AnimeLibraryItemData>>))]
[JsonSerializable(typeof(System.Tuple<System.DateTime, List<MangaLibraryItemData>>))]
[JsonSerializable(typeof(AnimeGeneralDetailsData))]
[JsonSerializable(typeof(ProfileData))]
internal partial class AppJsonContext : JsonSerializerContext
{
}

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

    /// <summary>
    ///     Returns a source-generated <see cref="System.Text.Json.Serialization.Metadata.JsonTypeInfo" />
    ///     when <typeparamref name="T" /> is registered in <see cref="AppJsonContext" />, or <c>null</c>
    ///     to fall back to the reflection serializer options.
    /// </summary>
    public static JsonTypeInfo<T> TryGetTypeInfo<T>()
        => AppJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>;
}
