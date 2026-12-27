using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Rescue launcher for installs on the <=0.8.3 updater (see csproj note).
// Two acquisition modes:
//  - Embedded (one-release integrated build): the real setup travels inside
//    this exe as a gzipped manifest resource; extract, verify, launch.
//  - Download (generic build): derive the target version from our own file
//    name (malplus_setup_{version}.exe, as named by the old updater),
//    download the real setup, verify against env/API digest, launch.
// Launch is always breakaway-from-job first (CREATE_BREAKAWAY_FROM_JOB),
// then cmd /c start (proven to survive the caller's exit), silent for Inno.
internal static class Program
{
    private const uint CREATE_BREAKAWAY_FROM_JOB = 0x01000000;
    private const string EmbeddedSetupResource = "MALPlusRescue.SetupGz";

    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "malplus_rescue.log");

    private static void Log(string msg)
    {
        try { File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss} {msg}\r\n"); } catch { }
    }

    private static string AssemblyMetadataValue(string key)
    {
        foreach (var attr in Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attr.Key, key, StringComparison.Ordinal)) return attr.Value;
        }
        return null;
    }

    private static bool TryExtractEmbeddedSetup(string destinationPath)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedSetupResource);
        if (stream == null) return false;
        Log("extracting embedded setup");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var file = File.Create(destinationPath);
        gzip.CopyTo(file);
        Log($"embedded setup extracted ({new FileInfo(destinationPath).Length} bytes)");
        return true;
    }

    private static async Task<string> FetchAssetDigestAsync(HttpClient http, string version, string assetName)
    {
        var apiBase = Environment.GetEnvironmentVariable("MALPLUS_RESCUE_API_URL")
            ?? "https://api.github.com";
        var url = $"{apiBase.TrimEnd('/')}/repos/idarkalex/MALPlus/releases/tags/v{version}";
        var json = await http.GetStringAsync(url);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    return digest.Substring("sha256:".Length);
                return digest;
            }
        }
        return null;
    }

    private static async Task<int> Main()
    {
        try
        {
            var selfPath = Environment.ProcessPath ?? "";
            var fileName = Path.GetFileName(selfPath);
            Log($"start self={selfPath}");

            var setupPath = Path.Combine(Path.GetTempPath(), "malplus_rescue_setup.exe");
            var expected = Environment.GetEnvironmentVariable("MALPLUS_RESCUE_SHA256")
                ?? AssemblyMetadataValue("RescueSha256");

            if (TryExtractEmbeddedSetup(setupPath))
            {
                if (!string.IsNullOrWhiteSpace(expected))
                {
                    string actual;
                    using (var fs = File.OpenRead(setupPath))
                        actual = Convert.ToHexString(SHA256.HashData(fs));
                    if (!string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        Log($"checksum mismatch expected={expected} actual={actual}");
                        return 3;
                    }
                    Log("checksum verified (embedded)");
                }
                return LaunchBreakaway(setupPath) ? 0 : 4;
            }

            // Download mode.
            var m = Regex.Match(fileName, @"malplus_setup_(.+)\.exe$", RegexOptions.IgnoreCase);
            var version = m.Success ? m.Groups[1].Value.Trim() : null;
            var url = Environment.GetEnvironmentVariable("MALPLUS_RESCUE_SETUP_URL");
            if (string.IsNullOrWhiteSpace(url))
            {
                if (string.IsNullOrWhiteSpace(version))
                {
                    Log("no version in file name and no MALPLUS_RESCUE_SETUP_URL; giving up");
                    return 2;
                }
                url = $"https://github.com/idarkalex/MALPlus/releases/download/v{version}/MALPlus-Setup-v{version}.exe";
            }

            Log($"downloading {url} -> {setupPath}");
            using (var http = new HttpClient())
            {
                http.Timeout = TimeSpan.FromMinutes(30);
                using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync();
                    await using var dst = File.Create(setupPath);
                    await src.CopyToAsync(dst);
                }
                Log($"downloaded {new FileInfo(setupPath).Length} bytes");

                if (string.IsNullOrWhiteSpace(expected) && !string.IsNullOrWhiteSpace(version))
                {
                    try { expected = await FetchAssetDigestAsync(http, version, $"MALPlus-Setup-v{version}.exe"); }
                    catch (Exception ex) { Log("digest lookup failed: " + ex.Message); }
                }
                if (string.IsNullOrWhiteSpace(expected))
                {
                    Log("no expected digest available; refusing to run unverified installer");
                    try { File.Delete(setupPath); } catch { }
                    return 3;
                }
                string actual;
                using (var fs = File.OpenRead(setupPath))
                    actual = Convert.ToHexString(SHA256.HashData(fs));
                if (!string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Log($"checksum mismatch expected={expected} actual={actual}");
                    try { File.Delete(setupPath); } catch { }
                    return 3;
                }
                Log("checksum verified");
            }

            return LaunchBreakaway(setupPath) ? 0 : 4;
        }
        catch (Exception ex)
        {
            Log("FAIL " + ex);
            return 1;
        }
    }

    private static bool LaunchBreakaway(string setupPath)
    {
        var args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
        if (TryCreateProcess(setupPath, args, CREATE_BREAKAWAY_FROM_JOB))
        {
            Log("launched real setup breakaway (silent)");
            return true;
        }
        var breakawayErr = Marshal.GetLastWin32Error();
        // Outside a job (or when the job forbids breakaway) CreateProcess with
        // the flag fails; cmd /c start is the proven fallback — the setup it
        // spawns survived the old app's exit in end-to-end testing.
        Log($"breakaway launch failed err={breakawayErr}; falling back to cmd /c start");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{setupPath}\" {args}",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Log("launched real setup via cmd /c start (silent)");
            return true;
        }
        catch (Exception ex)
        {
            Log("cmd start fallback failed: " + ex.Message);
        }
        if (TryCreateProcess(setupPath, args, 0))
        {
            Log("launched real setup without breakaway flag (may not survive caller exit)");
            return true;
        }
        Log($"plain launch also failed err={Marshal.GetLastWin32Error()}");
        return false;
    }

    private static bool TryCreateProcess(string exePath, string arguments, uint creationFlags)
    {
        var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        var cmdLine = $"\"{exePath}\" {arguments}";
        var ok = CreateProcess(null, cmdLine, IntPtr.Zero, IntPtr.Zero, false,
            creationFlags, IntPtr.Zero, Path.GetDirectoryName(exePath), ref si, out var pi);
        if (ok)
        {
            CloseHandle(pi.hProcess);
            CloseHandle(pi.hThread);
        }
        return ok;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string? lpApplicationName, string lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles,
        uint dwCreationFlags, IntPtr lpEnvironment, string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
