using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.AdapterModels;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Notifications;

namespace MALPlus.Services;


public class MauiDispatcherAdapter : IDispatcherAdapter
{
    public void Run(Action action)
    {
        if (MainThread.IsMainThread)
            action();
        else
            MainThread.BeginInvokeOnMainThread(action);
    }
}

public class MauiClipboardProvider : IClipboardProvider
{
    public void SetText(string text)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Clipboard.Default.SetTextAsync(text ?? string.Empty);
        });
    }
}

public class MauiConnectionInfoProvider : IConnectionInfoProvider
{
    private bool _subscribed;

    public void Init()
    {
        UpdateConnectionStatus();
        if (_subscribed)
            return;

        Connectivity.Current.ConnectivityChanged += (_, e) => HasInternetConnection = e.NetworkAccess != NetworkAccess.None;
        _subscribed = true;
    }

    private void UpdateConnectionStatus()
    {
        HasInternetConnection = Connectivity.NetworkAccess != NetworkAccess.None;
    }

    public bool HasInternetConnection { get; set; }
}

public class MauiShareProvider : IShareProvider
{
    public void Share(string message)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(new ShareTextRequest { Text = message ?? string.Empty });
        });
    }

    public void Share(string message, string imagePath)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
#if ANDROID
            try
            {
                if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
                {
                    var activity = Platform.CurrentActivity ?? Android.App.Application.Context;
                    var intent = new Android.Content.Intent(Android.Content.Intent.ActionSend);
                    intent.SetType("image/png");

                    var javaFile = new Java.IO.File(imagePath);
                    var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(
                        activity,
                        $"{activity.PackageName}.fileprovider",
                        javaFile);

                    intent.PutExtra(Android.Content.Intent.ExtraStream, uri);
                    if (!string.IsNullOrEmpty(message))
                    {
                        intent.PutExtra(Android.Content.Intent.ExtraText, message);
                    }
                    intent.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);

                    var chooser = Android.Content.Intent.CreateChooser(intent, "Share");
                    chooser.AddFlags(Android.Content.ActivityFlags.NewTask);
                    activity.StartActivity(chooser);
                    return;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("MauiAdapters", "MALPLUS Native Share with image failed: " + ex.Message);
            }
#endif
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = "Share",
                    File = new ShareFile(imagePath)
                });
            }
            else
            {
                await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(new ShareTextRequest
                {
                    Text = message ?? string.Empty
                });
            }
        });
    }
}

public class MauiImageDownloaderService : IImageDownloaderService
{
    private static readonly HttpClient SharedClient = new();

    public void DownloadImage(string url, string suggestedFilename, bool animeConver)
    {
        DownloadImageDefault(url, suggestedFilename, animeConver);
    }

    public void DownloadImageDefault(string url, string suggestedFilename, bool animeCover)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var bytes = await SharedClient.GetByteArrayAsync(url).ConfigureAwait(false);
                var path = Path.Combine(FileSystem.CacheDirectory, suggestedFilename ?? "image.jpg");
                await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLog.Warn("ImageDownloader", "Download failed: " + ex.GetType().Name);
            }
        });
    }
}

public class MauiChangeLogProvider : IChangeLogProvider
{
    public bool NewChangelog { get; set; }
    public string CurrentVersion => AppInfo.VersionString;
    public string DateWithVersion => AppInfo.VersionString;
    public List<string> Changelog => new();
}

public class MauiSystemControlsLauncher : ISystemControlsLauncherService
{
    public void LaunchUri(Uri uri)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Launcher.Default.OpenAsync(uri);
        });
    }
}
