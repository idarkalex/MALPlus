using System;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm
{
    public class AppUpdateInfo
    {
        public string Version { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleaseName { get; set; }
        public string ReleaseNotes { get; set; }
        public string HtmlUrl { get; set; }
        public string Architecture { get; set; }
        /// <summary>SHA-256 hex digest of the selected asset, when the feed provides one.</summary>
        public string Checksum { get; set; }
    }

    public class AppUpdateQuery
    {
        private const string ReleasesUrl = "https://api.github.com/repos/idarkalex/MALPlus/releases";
        public static string CustomReleasesUrl { get; set; } =
            Environment.GetEnvironmentVariable("MALPLUS_UPDATE_URL");
        private static readonly HttpClient _httpClient = CreateHttpClient();

        public static Func<string> TargetArchitectureProvider { get; set; }

        /// <summary>Set by the app shell: true on packaged (MSIX) Windows installs.</summary>
        public static Func<bool> IsPackagedProvider { get; set; }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MALPlus/0.9.3");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            return client;
        }

        public AppUpdateQuery()
        {
        }

        private static string ParseSha256Digest(JsonElement asset)
        {
            var digest = asset.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String
                ? dg.GetString()
                : null;
            if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                return digest.Substring("sha256:".Length).Trim();
            return null;
        }

        public async Task<AppUpdateInfo> GetUpdateInfo()
        {
            try
            {
                var fetchUrl = CustomReleasesUrl ?? ReleasesUrl;
                var json = await _httpClient.GetStringAsync(fetchUrl);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return null;

                var targetArch = TargetArchitectureProvider?.Invoke()?.ToLowerInvariant();
                if (string.IsNullOrEmpty(targetArch))
                {
                    var pArch = RuntimeInformation.ProcessArchitecture;
                    targetArch = (pArch == Architecture.X64 || pArch == Architecture.X86)
                        ? "x86_64"
                        : "arm64";
                }

                bool wantsX64 = targetArch.Contains("x86") || targetArch.Contains("x64");

                foreach (var release in doc.RootElement.EnumerateArray())
                {
                    if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                        continue;

                    var tagName = release.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String
                        ? tag.GetString()
                        : null;
                    if (string.IsNullOrEmpty(tagName))
                        continue;

                    var releaseName = release.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                        ? name.GetString()
                        : tagName;

                    // Exclude legacy Xamarin / MALClient builds (e.g. MALClient v1.2.1)
                    if (releaseName.Contains("MALClient", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var versionStr = tagName.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                        ? tagName.Substring(1)
                        : tagName;

                    string bestCandidateUrl = null, bestCandidateHash = null;
                    string fallbackUrl = null, fallbackHash = null;
                    // Windows asset categories (packaged installs must be offered
                    // the .msixbundle/.msix, never the setup .exe).
                    string winMsixBundleUrl = null, winMsixBundleHash = null;
                    string winMsixUrl = null, winMsixHash = null;
                    string winSetupUrl = null, winSetupHash = null;
                    string winFallbackUrl = null, winFallbackHash = null;

                    if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var asset in assets.EnumerateArray())
                        {
                            var assetName = asset.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String
                                ? an.GetString()
                                : "";

                            // Exclude legacy com.idarkalex.malclient.apk
                            if (assetName.Contains("malclient", StringComparison.OrdinalIgnoreCase))
                                continue;

                            bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
                            if (isWindows)
                            {
                                var assetUrl = asset.TryGetProperty("browser_download_url", out var url) && url.ValueKind == JsonValueKind.String
                                    ? url.GetString()
                                    : null;
                                if (assetUrl == null)
                                    continue;

                                string digest = ParseSha256Digest(asset);

                                if (assetName.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase))
                                {
                                    winMsixBundleUrl ??= assetUrl;
                                    winMsixBundleHash ??= digest;
                                }
                                else if (assetName.EndsWith(".msix", StringComparison.OrdinalIgnoreCase))
                                {
                                    winMsixUrl ??= assetUrl;
                                    winMsixHash ??= digest;
                                }
                                else if (assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                         (assetName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                                          assetName.Contains("installer", StringComparison.OrdinalIgnoreCase)))
                                {
                                    winSetupUrl ??= assetUrl;
                                    winSetupHash ??= digest;
                                }
                                else if (assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                         assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                                {
                                    winFallbackUrl ??= assetUrl;
                                    winFallbackHash ??= digest;
                                }
                            }
                            else
                            {
                                if (!assetName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                                    continue;

                                var assetUrl = asset.TryGetProperty("browser_download_url", out var url) && url.ValueKind == JsonValueKind.String
                                    ? url.GetString()
                                    : null;
                                if (assetUrl == null)
                                    continue;

                                var digest = ParseSha256Digest(asset);
                                bool assetIsX64 = assetName.Contains("x86_64", StringComparison.OrdinalIgnoreCase) ||
                                                  assetName.Contains("x64", StringComparison.OrdinalIgnoreCase);
                                bool assetIsArm64 = assetName.Contains("arm64", StringComparison.OrdinalIgnoreCase);

                                if (wantsX64 && assetIsX64)
                                {
                                    bestCandidateUrl = assetUrl;
                                    bestCandidateHash = digest;
                                    break;
                                }
                                if (!wantsX64 && assetIsArm64)
                                {
                                    bestCandidateUrl = assetUrl;
                                    bestCandidateHash = digest;
                                    break;
                                }

                                if (fallbackUrl == null)
                                {
                                    if (wantsX64 && !assetIsArm64) { fallbackUrl = assetUrl; fallbackHash = digest; }
                                    else if (!wantsX64 && !assetIsX64) { fallbackUrl = assetUrl; fallbackHash = digest; }
                                }
                            }
                        }
                    }

                    string downloadUrl;
                    string checksum = null;
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        bool packaged = false;
                        try { packaged = IsPackagedProvider?.Invoke() ?? false; } catch { }
                        if (packaged)
                        {
                            downloadUrl = winMsixBundleUrl ?? winMsixUrl ?? winSetupUrl ?? winFallbackUrl;
                            checksum = winMsixBundleUrl != null ? winMsixBundleHash
                                : winMsixUrl != null ? winMsixHash
                                : winSetupUrl != null ? winSetupHash : winFallbackHash;
                        }
                        else
                        {
                            downloadUrl = winSetupUrl ?? winFallbackUrl ?? winMsixBundleUrl ?? winMsixUrl;
                            checksum = winSetupUrl != null ? winSetupHash
                                : winFallbackUrl != null ? winFallbackHash
                                : winMsixBundleUrl != null ? winMsixBundleHash : winMsixHash;
                        }
                    }
                    else
                    {
                        downloadUrl = bestCandidateUrl ?? fallbackUrl;
                        checksum = bestCandidateUrl != null ? bestCandidateHash : fallbackHash;
                    }

                    var htmlUrl = release.TryGetProperty("html_url", out var hu) && hu.ValueKind == JsonValueKind.String
                        ? hu.GetString()
                        : $"https://github.com/idarkalex/MALPlus/releases/tag/{tagName}";

                    return new AppUpdateInfo
                    {
                        Version = versionStr,
                        ReleaseName = releaseName,
                        ReleaseNotes = release.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                            ? body.GetString()
                            : "",
                        DownloadUrl = downloadUrl,
                        HtmlUrl = htmlUrl,
                        Architecture = wantsX64 ? "x86_64" : "arm64",
                        Checksum = downloadUrl != null ? checksum : null
                    };
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AppUpdateQuery error: {ex.Message}");
            }

            return null;
        }
    }
}
