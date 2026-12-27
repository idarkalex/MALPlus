#if WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using MALPlus.XShared.BL;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Platforms.Windows;

public static class WindowsTrayService
{
    private const int WmUser = 0x0400;
    private const int WmTrayIcon = WmUser + 42;
    private const int WmCommand = 0x0111;
    private const int WmDestroy = 0x0002;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfGrayed = 0x00000001;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmNonotify = 0x0080;
    private const uint TpmReturncmd = 0x0100;

    private const int CmdOpen = 1001;
    private const int CmdCheckNow = 1002;
    private const int CmdExit = 1003;
    private const int CmdAiringBase = 2000;

    private const int GwlpWndproc = -4;
    private const uint ImageIcon = 1;
    private const uint LrLoadfromfile = 0x00000010;
    private const uint LrDefaultsize = 0x00000040;
    private const int SwRestore = 9;
    private const int SwShow = 5;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr _hwnd;
    private static IntPtr _hIcon;
    private static bool _ownsIcon;
    private static IntPtr _prevWndProc;
    private static WndProcDelegate _wndProcDelegate;
    private static bool _added;
    private static string _tooltip = "MAL+";

    public static void Initialize(Microsoft.UI.Xaml.Window nativeWindow)
    {
        if (nativeWindow == null || _added)
            return;

        try
        {
            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
            if (_hwnd == IntPtr.Zero)
                return;

            var icoPath = Path.Combine(AppContext.BaseDirectory, "appicon.ico");
            if (!File.Exists(icoPath))
                icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "appicon.ico");

            if (File.Exists(icoPath))
            {
                _hIcon = LoadImageW(IntPtr.Zero, icoPath, ImageIcon, 16, 16, LrLoadfromfile | LrDefaultsize);
                _ownsIcon = _hIcon != IntPtr.Zero;
            }

            if (_hIcon == IntPtr.Zero)
            {
                _hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION
                _ownsIcon = false;
            }

            _wndProcDelegate = WndProc;
            var newProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
            _prevWndProc = SetWindowLongPtrW(_hwnd, GwlpWndproc, newProcPtr);

            var data = CreateNotifyIconData(_tooltip);
            _added = Shell_NotifyIconW(NimAdd, ref data);
            UpdateTooltipFromSnapshot();
        }
        catch (Exception ex)
        {
            Services.AppLog.Warn("WindowsTray", "Initialize failed: " + ex.Message);
        }
    }

    public static void UpdateTooltipFromSnapshot()
    {
        if (!_added || _hwnd == IntPtr.Zero)
            return;

        try
        {
            var items = LoadTodayAiring();
            var tip = items.Count > 0
                ? $"MAL+ — {items.Count} airing today"
                : "MAL+ — Airing & Notifications";

            if (tip.Length > 127)
                tip = tip[..127];

            _tooltip = tip;
            var data = CreateNotifyIconData(_tooltip);
            Shell_NotifyIconW(NimModify, ref data);
        }
        catch { }
    }

    public static void Shutdown()
    {
        if (!_added)
            return;
        try
        {
            var data = CreateNotifyIconData(string.Empty);
            Shell_NotifyIconW(NimDelete, ref data);
            _added = false;
        }
        catch { }
        try
        {
            if (_hwnd != IntPtr.Zero && _prevWndProc != IntPtr.Zero)
            {
                SetWindowLongPtrW(_hwnd, GwlpWndproc, _prevWndProc);
                _prevWndProc = IntPtr.Zero;
            }
            if (_ownsIcon && _hIcon != IntPtr.Zero)
            {
                DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
                _ownsIcon = false;
            }
        }
        catch { }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmTrayIcon)
        {
            var mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonUp || mouseMsg == WmLButtonDblClk)
            {
                RestoreWindow();
            }
            else if (mouseMsg == WmRButtonUp)
            {
                ShowContextMenu();
            }
        }
        else if (msg == WmDestroy)
        {
            Shutdown();
        }

        return _prevWndProc != IntPtr.Zero
            ? CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static void RestoreWindow()
    {
        if (_hwnd == IntPtr.Zero)
            return;
        ShowWindow(_hwnd, SwRestore);
        ShowWindow(_hwnd, SwShow);
        SetForegroundWindow(_hwnd);
    }

    private static void ShowContextMenu()
    {
        try
        {
            var hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero)
                return;

            var todayItems = LoadTodayAiring().Take(5).ToList();
            if (todayItems.Count > 0)
            {
                AppendMenuW(hMenu, MfString | MfGrayed, 0, "Airing Today:");
                for (int i = 0; i < todayItems.Count; i++)
                {
                    var item = todayItems[i];
                    var label = $"{item.TimeLabel}  {item.Title} (Ep {item.Episode})";
                    if (label.Length > 60) label = label[..57] + "...";
                    AppendMenuW(hMenu, MfString, (UIntPtr)(CmdAiringBase + i), label);
                }
            }
            else
            {
                AppendMenuW(hMenu, MfString | MfGrayed, 0, "No shows airing today");
            }

            AppendMenuW(hMenu, MfSeparator, 0, null);
            AppendMenuW(hMenu, MfString, CmdCheckNow, "Check notifications now");
            AppendMenuW(hMenu, MfString, CmdOpen, "Open MAL+");
            AppendMenuW(hMenu, MfSeparator, 0, null);
            AppendMenuW(hMenu, MfString, CmdExit, "Exit MAL+");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            var cmd = TrackPopupMenu(hMenu, TpmRightButton | TpmReturncmd | TpmNonotify, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
            DestroyMenu(hMenu);

            if (cmd == CmdOpen)
            {
                RestoreWindow();
            }
            else if (cmd == CmdCheckNow)
            {
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    try
                    {
                        var mgr = ResourceLocator.NotificationsTaskManager;
                        if (mgr != null)
                            await mgr.RunNotificationsCheckNowAsync(true).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Services.AppLog.Warn("WindowsTray", "Manual check failed: " + ex.Message);
                    }
                });
            }
            else if (cmd == CmdExit)
            {
                Shutdown();
                Microsoft.Maui.Controls.Application.Current?.Quit();
            }
            else if (cmd >= CmdAiringBase && cmd < CmdAiringBase + todayItems.Count)
            {
                var picked = todayItems[cmd - CmdAiringBase];
                RestoreWindow();
                Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        if (Microsoft.Maui.Controls.Shell.Current != null)
                            await Microsoft.Maui.Controls.Shell.Current.GoToAsync($"animedetails?id={picked.MalId}&manga=false");
                    }
                    catch { }
                });
            }
        }
        catch (Exception ex)
        {
            Services.AppLog.Warn("WindowsTray", "ShowContextMenu failed: " + ex.Message);
        }
    }

    private static List<WidgetAiringItem> LoadTodayAiring()
    {
        try
        {
            var path = Path.Combine(Microsoft.Maui.Storage.FileSystem.AppDataDirectory, NotificationCheckService.WidgetCacheFile);
            if (!File.Exists(path))
                return new List<WidgetAiringItem>();
            var snapshot = JsonSerializer.Deserialize<WidgetAiringSnapshot>(File.ReadAllText(path));
            return snapshot?.Items?.Where(x => x.IsToday).ToList() ?? new List<WidgetAiringItem>();
        }
        catch
        {
            return new List<WidgetAiringItem>();
        }
    }

    private static NOTIFYICONDATAW CreateNotifyIconData(string tip)
    {
        return new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayIcon,
            hIcon = _hIcon,
            szTip = tip ?? string.Empty
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
#endif
