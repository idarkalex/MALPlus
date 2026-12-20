using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.BL;
using MALPlus.XShared.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using MALPlus.XShared.Utils;
using IHandyDataStorage = MALPlus.XShared.ViewModels.Interfaces.IHandyDataStorage;

namespace MALPlus.XShared.ViewModels
{
    public static class ResourceLocator
    {
        public static IApplicationDataService ApplicationDataService
            => AppServices.Get<IApplicationDataService>();

        public static IPasswordVault PasswordVaultProvider => AppServices.Get<IPasswordVault>();

        public static IDataCache DataCacheService => AppServices.Get<IDataCache>();

        public static IMessageDialogProvider MessageDialogProvider => AppServices.Get<IMessageDialogProvider>();

        public static IClipboardProvider ClipboardProvider => AppServices.Get<IClipboardProvider>();

        public static ISystemControlsLauncherService SystemControlsLauncherService  => AppServices.Get<ISystemControlsLauncherService>();

        public static IImageDownloaderService ImageDownloaderService  => AppServices.Get<IImageDownloaderService>();

        public static ILocalDiagnosticsProvider LocalDiagnostics => AppServices.Get<ILocalDiagnosticsProvider>();

        public static IChangeLogProvider  ChangelogProvider  => AppServices.Get<IChangeLogProvider>();

        public static IHandyDataStorage HandyDataStorage => AppServices.Get<IHandyDataStorage>();

        public static ICssManager CssManager => AppServices.Get<ICssManager>();

        public static IMalHttpContextProvider MalHttpContextProvider => AppServices.Get<IMalHttpContextProvider>();

        public static ISnackbarProvider SnackbarProvider => AppServices.Get<ISnackbarProvider>();

        public static IConnectionInfoProvider ConnectionInfoProvider => AppServices.Get<IConnectionInfoProvider>();

        public static IDispatcherAdapter DispatcherAdapter => AppServices.Get<IDispatcherAdapter>();

        public static IAiringInfoProvider AiringInfoProvider => AppServices.Get<IAiringInfoProvider>();

        public static IDialogsProvider DialogsProvider => AppServices.Get<IDialogsProvider>();

        public static IShareManager ShareManager => AppServices.Get<IShareManager>();

        public static IEnglishTitlesProvider EnglishTitlesProvider => AppServices.Get<IEnglishTitlesProvider>();

        public static INotificationsTaskManager NotificationsTaskManager => TryGetOptional<INotificationsTaskManager>();

        public static IPinTileService PinTileService => TryGetOptional<IPinTileService>();

        public static ICalendarExportProvider CalendarExportProvider => TryGetOptional<ICalendarExportProvider>();

        private static T TryGetOptional<T>() where T : class
        {
            try
            {
                return AppServices.Get<T>();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        ///     Null until a platform registers one, which is why every caller null-checks it: a
        ///     sign-out has to work on platforms that have no cookie jar at all.
        /// </summary>
        public static IMalWebSessionCleaner MalWebSessionCleaner
        {
            get
            {
                try
                {
                    return AppServices.Get<IMalWebSessionCleaner>();
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        // Purely shared interfaces

        public static IAnimeLibraryDataStorage AnimeLibraryDataStorage  => AppServices.Get<IAnimeLibraryDataStorage>();

        public static void RegisterBase()
        {
            AppServices.Services.AddSingleton<IAnimeLibraryDataStorage, AnimeLibraryDataStorage>();
            AppServices.Services.AddSingleton<IHandyDataStorage, HandyDataStorage>();
            AppServices.Services.AddSingleton<IAiringInfoProvider, AiringInfoProvider>();
            AppServices.Services.AddSingleton<IShareManager, ShareManager>();
            AppServices.Services.AddSingleton<IEnglishTitlesProvider, EnglishTitlesProvider>();
        }

        #region UsedByBackgroundTask

        public static void RegisterPasswordVaultAdapter(IPasswordVault vault)
        {
            AppServices.Services.AddSingleton<IPasswordVault>(_ => vault);
        }

        public static void RegisterAppDataServiceAdapter(IApplicationDataService appData)
        {
            AppServices.Services.AddSingleton<IApplicationDataService>(_ => appData);
        }

        public static void RegisterMessageDialogAdapter(IMessageDialogProvider msgDialog)
        {
            AppServices.Services.AddSingleton<IMessageDialogProvider>(_ => msgDialog);
        }

        public static void RegisterHttpContextAdapter(IMalHttpContextProvider httpContext)
        {
            AppServices.Services.AddSingleton<IMalHttpContextProvider>(_ => httpContext);
        }

        public static void RegisterDataCacheAdapter(IDataCache dataCache)
        {
            AppServices.Services.AddSingleton<IDataCache>(_ => dataCache);
        }

        /// <summary>
        ///     Destroys the MAL website session cookies on sign-out. Optional on purpose: the login
        ///     page asks for it lazily, because a platform with no cookie jar (or a Core unit test)
        ///     simply has nothing to clear and must not be forced to register a no-op.
        /// </summary>
        public static void RegisterMalWebSessionCleaner(IMalWebSessionCleaner cleaner)
        {
            AppServices.Services.AddSingleton<IMalWebSessionCleaner>(_ => cleaner);
        }
        #endregion

    }
}
