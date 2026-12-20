using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using Microsoft.Extensions.DependencyInjection;

namespace MALPlus.Services;

public static class MauiViewModelLocator
{
    public static void RegisterDependencies()
    {
        if (AppServices.IsBuilt)
            return;

        ViewModelLocator.Mobile = true;

        ViewModelLocator.RegisterBase();

        var services = AppServices.Services;

        services.AddSingleton<MauiMainViewModel>();
        services.AddSingleton<MainViewModelBase>(sp => sp.GetRequiredService<MauiMainViewModel>());
        services.AddSingleton<INavMgr, MauiNavMgr>();

        services.AddSingleton<IDataCache, MauiDataCache>();
        services.AddSingleton<IPasswordVault, MauiPasswordVault>();
        services.AddSingleton<IApplicationDataService, MauiApplicationDataService>();
        services.AddSingleton<IClipboardProvider, MauiClipboardProvider>();
        services.AddSingleton<ISystemControlsLauncherService, MauiSystemControlsLauncher>();
        services.AddSingleton<IMessageDialogProvider, MauiMessageDialogProvider>();
        services.AddSingleton<IImageDownloaderService, MauiImageDownloaderService>();
        services.AddSingleton<ILocalDiagnosticsProvider, MauiLocalDiagnosticsProvider>();
        services.AddSingleton<ICssManager, MauiCssManager>();
        services.AddSingleton<IChangeLogProvider, MauiChangeLogProvider>();
        services.AddSingleton<IMalHttpContextProvider, MauiMalHttpContextProvider>();
        services.AddSingleton<IMalWebSessionCleaner, MalWebSessionCleaner>();
        services.AddSingleton<ISnackbarProvider, MauiSnackbarProvider>();
        services.AddSingleton<IConnectionInfoProvider, MauiConnectionInfoProvider>();
        services.AddSingleton<IDispatcherAdapter, MauiDispatcherAdapter>();
        services.AddSingleton<IDialogsProvider, MauiDialogsProvider>();
        services.AddSingleton<IShareProvider, MauiShareProvider>();
        services.AddSingleton<INotificationsTaskManager, MauiNotificationsTaskManager>();
        services.AddSingleton<IPinTileService, MauiPinTileService>();
        services.AddSingleton<ICalendarExportProvider, MauiCalendarExportProvider>();

#if ANDROID
        MALPlus.XShared.BL.NotificationCheckService.OnWidgetDataUpdated = () =>
        {
            var ctx = Android.App.Application.Context;
            MALPlus.Platforms.Android.Widgets.CalendarWidgetProvider.NotifyDataChanged(ctx);
            MALPlus.Platforms.Android.Widgets.WatchingWidgetProvider.NotifyDataChanged(ctx);
        };
#elif WINDOWS
        MALPlus.XShared.BL.NotificationCheckService.OnWidgetDataUpdated = () =>
            MALPlus.Platforms.Windows.WindowsTrayService.UpdateTooltipFromSnapshot();
#endif

        // The manga list is the same view model type as the anime list, under a key. This is what
        // SimpleIoc's GetInstance<T>("manga") used to express. The constructor dependency is
        // resolved from the container, the same as the default registration.
        services.AddKeyedSingleton<AnimeListViewModel>("manga");

        services.AddSingleton<MauiSettingsViewModel>();
        services.AddSingleton<SettingsViewModelBase>(sp => sp.GetRequiredService<MauiSettingsViewModel>());

        AppServices.Build();
    }
}