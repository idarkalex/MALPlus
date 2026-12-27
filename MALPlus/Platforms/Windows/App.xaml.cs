using Microsoft.UI.Xaml;

namespace MALPlus.WinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : MauiWinUIApplication
{
#if DEBUG
    // Rooted for the process lifetime (file-driven smoke commands, see below).
    private static System.IO.FileSystemWatcher _smokeWatcher;
#endif
	/// <summary>
	/// Initializes the singleton application object. This is the first line of authored code
	/// executed, and as such is the logical equivalent of main() or WinMain().
	/// </summary>
	public App()
	{
		// Allow WebView2 autoplay (OP/ED & theme players) without requiring an extra click per video.
		var existingWebViewArgs = Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS") ?? string.Empty;
		if (!existingWebViewArgs.Contains("--autoplay-policy", StringComparison.OrdinalIgnoreCase))
		{
			Environment.SetEnvironmentVariable(
				"WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
				string.IsNullOrWhiteSpace(existingWebViewArgs)
					? "--autoplay-policy=no-user-gesture-required"
					: existingWebViewArgs + " --autoplay-policy=no-user-gesture-required");
		}

		this.InitializeComponent();
		var crashLogDir = System.IO.Path.Combine(
			System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
			"MALPlus", "logs");
		var logFile = System.IO.Path.Combine(crashLogDir, "winui_crash.log");
		var crashLogLock = new object();
		void WriteCrashLog(string msg)
		{
			try
			{
				lock (crashLogLock)
				{
					System.IO.Directory.CreateDirectory(crashLogDir);
					var info = new System.IO.FileInfo(logFile);
					if (info.Exists && info.Length > 1024 * 1024)
					{
						var rotated = logFile + ".old";
						System.IO.File.Move(logFile, rotated, overwrite: true);
					}
					System.IO.File.AppendAllText(logFile, $"[{System.DateTime.Now:O}] {msg}\n");
				}
			}
			catch { }
		}
		UnhandledException += (sender, e) =>
		{
			var msg = $"[WINUI UNHANDLED] {e.Message}\nException: {e.Exception}\nStackTrace: {e.Exception?.StackTrace}";
			System.Diagnostics.Debug.WriteLine(msg);
			Console.WriteLine(msg);
			WriteCrashLog(msg);
		};
		AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
		{
			var msg = $"[APPDOMAIN UNHANDLED] {e.ExceptionObject}";
			System.Diagnostics.Debug.WriteLine(msg);
			Console.WriteLine(msg);
			WriteCrashLog(msg);
		};
		TaskScheduler.UnobservedTaskException += (sender, e) =>
		{
			var msg = $"[UNOBSERVED TASK] {e.Exception}";
			System.Diagnostics.Debug.WriteLine(msg);
			Console.WriteLine(msg);
			WriteCrashLog(msg);
		};
#if DEBUG
		// File-driven smoke commands on desktop (Debug only): write
		// "cmd|arg|seq" to smoke_cmd.txt in the app-data dir and the
		// DebugSmokeRunner executes it (results land in malplus.log as
		// MALPLUS_SMOKE lines). Mirrors the Android broadcast entry point.
		try
		{
			var dir = Microsoft.Maui.Storage.FileSystem.AppDataDirectory;
			_smokeWatcher = new System.IO.FileSystemWatcher(dir, "smoke_cmd.txt")
			{
				EnableRaisingEvents = true
			};
			System.IO.FileSystemEventHandler onSmoke = (_, _) =>
			{
				try
				{
					System.Threading.Thread.Sleep(150);
					var path = System.IO.Path.Combine(dir, "smoke_cmd.txt");
					var text = System.IO.File.ReadAllText(path).Trim();
					try { System.IO.File.Delete(path); } catch { }
					var parts = text.Split('|');
					if (parts.Length >= 1 && parts[0].Length > 0)
					{
						MALPlus.Services.DebugSmokeRunner.Execute(
							parts[0].Trim(),
							parts.Length > 1 ? parts[1].Trim() : string.Empty,
							parts.Length > 2 ? parts[2].Trim() : "file");
					}
				}
				catch { }
			};
			_smokeWatcher.Created += onSmoke;
			_smokeWatcher.Changed += onSmoke;
		}
		catch { }
#endif
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
