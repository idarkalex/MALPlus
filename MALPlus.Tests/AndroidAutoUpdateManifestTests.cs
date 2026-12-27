using System.Xml.Linq;

namespace MALPlus.Tests;

public class AndroidAutoUpdateManifestTests
{
    private static readonly XNamespace AndroidNs = "http://schemas.android.com/apk/res/android";

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MALPlus.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing MALPlus.sln.");
    }

    [Fact]
    public void AndroidManifest_DeclaresRequestInstallPackagesPermission()
    {
        var manifestPath = Path.Combine(FindRepoRoot(), "MALPlus", "Platforms", "Android", "AndroidManifest.xml");
        Assert.True(File.Exists(manifestPath), $"AndroidManifest.xml not found at {manifestPath}");

        var doc = XDocument.Load(manifestPath);
        var hasPermission = doc.Root!
            .Elements("uses-permission")
            .Any(e => string.Equals(
                (string)e.Attribute(AndroidNs + "name"),
                "android.permission.REQUEST_INSTALL_PACKAGES",
                StringComparison.Ordinal));

        Assert.True(hasPermission,
            "AndroidManifest.xml MUST declare android.permission.REQUEST_INSTALL_PACKAGES so in-app APK auto-updates work on Android 8+.");
    }

    [Fact]
    public void AndroidManifest_DeclaresFileProviderForApkUpdates()
    {
        var manifestPath = Path.Combine(FindRepoRoot(), "MALPlus", "Platforms", "Android", "AndroidManifest.xml");
        var doc = XDocument.Load(manifestPath);

        var provider = doc.Root!
            .Element("application")?
            .Elements("provider")
            .FirstOrDefault(p => string.Equals(
                (string)p.Attribute(AndroidNs + "name"),
                "androidx.core.content.FileProvider",
                StringComparison.Ordinal));

        Assert.NotNull(provider);
        Assert.Equal("${applicationId}.fileprovider", (string)provider.Attribute(AndroidNs + "authorities"));
        Assert.Equal("true", (string)provider.Attribute(AndroidNs + "grantUriPermissions"));
    }

    [Fact]
    public void FilePathsXml_ExposesCacheDirectoryForDownloadedApks()
    {
        var filePathsXml = Path.Combine(FindRepoRoot(), "MALPlus", "Platforms", "Android", "Resources", "xml", "file_paths.xml");
        Assert.True(File.Exists(filePathsXml), $"file_paths.xml not found at {filePathsXml}");

        var doc = XDocument.Load(filePathsXml);
        var hasCachePath = doc.Root!
            .Elements("cache-path")
            .Any();

        Assert.True(hasCachePath,
            "file_paths.xml MUST expose <cache-path> because AppUpdateService downloads APKs into FileSystem.CacheDirectory.");
    }
}
