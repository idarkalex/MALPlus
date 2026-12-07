using System.Text.Json;
using System.Text.Json.Serialization;

namespace MALPlus.XShared.Utils;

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
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };
}
