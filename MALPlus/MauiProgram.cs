using MALPlus.Services;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace MALPlus;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("inter_regular.ttf", "Inter");
                fonts.AddFont("inter_medium.ttf", "InterMedium");
                fonts.AddFont("inter_semibold.ttf", "InterSemiBold");
                fonts.AddFont("inter_bold.ttf", "InterBold");
                fonts.AddFont("fontawesomewebfont.ttf", "FontAwesome");
            });

        MauiViewModelLocator.RegisterDependencies();

#if WINDOWS
        MALPlus.XShared.Comm.AppUpdateQuery.IsPackagedProvider = () =>
        {
            try { _ = Windows.ApplicationModel.Package.Current; return true; }
            catch { return false; }
        };

        builder.ConfigureImageSources(services =>
        {
            services.AddService<IFileImageSource, Platforms.Windows.WindowsFileImageSourceService>();
        });

        Microsoft.Maui.Handlers.ImageHandler.Mapper.PrependToMapping("WindowsBareImageFix", (handler, view) =>
        {
            if (view.Source is FileImageSource fis && !string.IsNullOrEmpty(fis.File))
            {
                var f = fis.File;
                if (!f.Contains('.'))
                {
                    fis.File = f + ".png";
                }
                else if (f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    fis.File = f[..^4] + ".png";
                }
            }
        });

        Microsoft.Maui.Handlers.ImageButtonHandler.Mapper.PrependToMapping("WindowsBareImageButtonFix", (handler, view) =>
        {
            if (view.Source is FileImageSource fis && !string.IsNullOrEmpty(fis.File))
            {
                var f = fis.File;
                if (!f.Contains('.'))
                {
                    fis.File = f + ".png";
                }
                else if (f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    fis.File = f[..^4] + ".png";
                }
            }
        });

        // Work around a .NET 11 MAUI WinUI ItemsViewHandler2 hang: when ItemsUpdatingScrollMode
        // defaults to KeepItemsInView, mutating or replacing ItemsSource dispatches
        // ItemsView.StartBringItemIntoView(0, ...), which can deadlock WinUI layout/measure (AppHangB1).
        static void EnsureKeepScrollOffset(Microsoft.Maui.IElementHandler handler, ItemsView view)
        {
            if (view != null && !view.IsSet(ItemsView.ItemsUpdatingScrollModeProperty))
                view.ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepScrollOffset;
        }
        Microsoft.Maui.Controls.Handlers.Items2.CollectionViewHandler2.Mapper.PrependToMapping(
            nameof(ItemsView.ItemsUpdatingScrollMode), EnsureKeepScrollOffset);
        Microsoft.Maui.Controls.Handlers.Items2.CollectionViewHandler2.Mapper.PrependToMapping(
            nameof(ItemsView.ItemsSource), EnsureKeepScrollOffset);

        Microsoft.Maui.Handlers.RefreshViewHandler.Mapper.AppendToMapping("WindowsDisablePullRefresh", (handler, view) =>
        {
            if (handler.PlatformView is Microsoft.UI.Xaml.Controls.RefreshContainer container)
            {
                container.Visualizer = null;
            }
            if (view != null)
            {
                view.IsRefreshing = false;
            }
        });
#endif

#if ANDROID
        MALPlus.XShared.Comm.AppUpdateQuery.TargetArchitectureProvider = () =>
        {
            try
            {
                var abis = Android.OS.Build.SupportedAbis;
                if (abis != null)
                {
                    foreach (var abi in abis)
                    {
                        if (abi.Equals("x86_64", StringComparison.OrdinalIgnoreCase) ||
                            abi.Equals("x86", StringComparison.OrdinalIgnoreCase))
                            return "x86_64";
                        if (abi.Equals("arm64-v8a", StringComparison.OrdinalIgnoreCase))
                            return "arm64";
                    }
                }
            }
            catch { }
            return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64 ? "x86_64" : "arm64";
        };

        Microsoft.Maui.Handlers.LabelHandler.Mapper.AppendToMapping("FixSingleLineNoWrap", (handler, view) =>
        {
            if (view is Label label && label.LineBreakMode == LineBreakMode.NoWrap)
            {
                handler.PlatformView.SetSingleLine(true);
            }
        });

        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("CleanEntryNoUnderline", (handler, view) =>
        {
            handler.PlatformView.Background = null;
            handler.PlatformView.SetBackgroundColor(Android.Graphics.Color.Transparent);
            handler.PlatformView.SetPadding(0, 0, 0, 0);
            handler.PlatformView.SetMinimumHeight(0);
            handler.PlatformView.Gravity = Android.Views.GravityFlags.CenterVertical;
        });

        // Route every RefreshView on Android (existing and future pages) through the unified
        // PullToRefreshObserver + PullToRefreshIndicator by disabling native SwipeRefreshLayout
        // interception and hiding its built-in spinner circle.
        static void SuppressNativeSwipeRefresh(Microsoft.Maui.Handlers.IRefreshViewHandler handler, IRefreshView view)
        {
            if (handler?.PlatformView is not AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout srl)
                return;

            srl.Enabled = false;
            srl.SetProgressViewOffset(false, -10000, -10000);
            srl.SetProgressBackgroundColorSchemeColor(Android.Graphics.Color.Transparent);
            srl.SetColorSchemeColors(Android.Graphics.Color.Transparent);

            for (int i = 0; i < srl.ChildCount; i++)
            {
                var child = srl.GetChildAt(i);
                if (child != null && child.GetType().Name.Contains("CircleImageView", StringComparison.Ordinal))
                {
                    child.Visibility = Android.Views.ViewStates.Gone;
                    child.Alpha = 0f;
                    child.ScaleX = 0f;
                    child.ScaleY = 0f;
                }
            }
        }

        Microsoft.Maui.Handlers.RefreshViewHandler.Mapper.AppendToMapping("UnifiedPullToRefresh", SuppressNativeSwipeRefresh);
        Microsoft.Maui.Handlers.RefreshViewHandler.Mapper.AppendToMapping(nameof(IView.IsEnabled), SuppressNativeSwipeRefresh);
        Microsoft.Maui.Handlers.RefreshViewHandler.Mapper.AppendToMapping(nameof(IRefreshView.IsRefreshing), SuppressNativeSwipeRefresh);
#endif

        return builder.Build();
    }
}
