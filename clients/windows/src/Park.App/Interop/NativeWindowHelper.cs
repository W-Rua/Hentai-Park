using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.Security.Credentials.UI;
using WinRT.Interop;

namespace Park.App.Interop;

public static partial class NativeWindowHelper
{
    private const uint WDA_NONE = 0x00000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint hWnd, uint dwAffinity);

    public static nint GetHwnd(Window window) => WindowNative.GetWindowHandle(window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    /// <summary>当前光标的屏幕物理像素坐标，用于自行驱动的窗口拖动。</summary>
    public static (int X, int Y) GetCursorScreenPosition()
    {
        var point = new NativePoint();
        return GetCursorPos(out point) ? (point.X, point.Y) : (0, 0);
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);

    /// <summary>左键是否仍处于按下状态；拖动窗口时用来判断该收尾。</summary>
    public static bool IsLeftMouseButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0;

    public static AppWindow GetAppWindow(Window window)
    {
        var hwnd = GetHwnd(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    /// <summary>
    /// Hardware-level anti-screenshot / screen-recording protection (Windows 10 2004+ / Windows 11).
    /// Equivalent to Android WindowManager.LayoutParams.FLAG_SECURE.
    /// </summary>
    public static bool ApplySecureScreen(Window window, bool enabled)
    {
        var hwnd = GetHwnd(window);
        if (hwnd == 0) return false;
        return SetWindowDisplayAffinity(hwnd, enabled ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    public static void ConfigureCustomTitleBar(Window window, bool isDark)
    {
        var appWindow = GetAppWindow(window);
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        // 不使用 ExtendsContentIntoTitleBar 自绘标题栏：在加载了运行时资源的环境里，
        // 这种模式下窗口一旦移动，WinUI 的指针输入会整体失效——点击、悬停全部无响应，
        // 移回原位也无法恢复，只能重启进程。改用系统标准标题栏后移动与输入都正常。
        window.ExtendsContentIntoTitleBar = false;

        var titleBar = appWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;
        titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var fg = isDark ? Windows.UI.Color.FromArgb(255, 236, 233, 227) : Windows.UI.Color.FromArgb(255, 31, 30, 28);
        var muted = isDark ? Windows.UI.Color.FromArgb(255, 163, 158, 148) : Windows.UI.Color.FromArgb(255, 98, 94, 87);
        var hoverBg = isDark ? Windows.UI.Color.FromArgb(24, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = fg;
        titleBar.ButtonInactiveForegroundColor = muted;
        titleBar.ButtonHoverBackgroundColor = hoverBg;
        titleBar.ButtonHoverForegroundColor = fg;
        titleBar.ButtonPressedBackgroundColor = hoverBg;
        titleBar.ButtonPressedForegroundColor = fg;
    }

    /// <summary>
    /// 按设计稿的 DIP 尺寸设置窗口：换算成物理像素，并夹在当前显示器工作区内。
    /// AppWindow.Resize 接收物理像素，直接传 DIP 会在 125%/150%/200% 缩放下把窗口压小。
    /// </summary>
    public static void ResizeWindow(Window window, int width, int height)
    {
        var appWindow = GetAppWindow(window);
        var hwnd = GetHwnd(window);
        var scale = hwnd == 0 ? 1.0 : GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0) scale = 1.0;

        var pixelWidth = (int)Math.Round(width * scale);
        var pixelHeight = (int)Math.Round(height * scale);
        // 系统标准标题栏会占去一部分客户区高度，用它的实际高度把内容尺寸补回来。
        var captionHeight = 32.0;
        try
        {
            var bar = appWindow.TitleBar;
            if (bar is not null && bar.Height > 0) captionHeight = bar.Height;
        }
        catch
        {
            // 取不到标题栏高度时按 32 DIP 的标准标题栏估算。
        }
        pixelHeight += (int)Math.Round(captionHeight * scale);
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (area.Width > 0 && area.Height > 0)
        {
            pixelWidth = Math.Min(pixelWidth, area.Width);
            pixelHeight = Math.Min(pixelHeight, area.Height);
        }

        appWindow.Resize(new SizeInt32(pixelWidth, pixelHeight));
    }

    /// <summary>在普通窗口与小窗（CompactOverlay）之间切换。</summary>
    public static bool ToggleCompactOverlay(Window window)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter.Kind == AppWindowPresenterKind.CompactOverlay)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            return false;
        }
        try
        {
            appWindow.SetPresenter(CompactOverlayPresenter.Create());
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ToggleFullScreen(Window window)
    {
        var appWindow = GetAppWindow(window);
        if (appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            return false;
        }
        appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        return true;
    }

    public static async Task<bool> IsWindowsHelloAvailableAsync()
    {
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            return availability == UserConsentVerifierAvailability.Available;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> AuthenticateWindowsHelloAsync(Window owner, string reason)
    {
        try
        {
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(GetHwnd(owner), reason);
            return result == UserConsentVerificationResult.Verified;
        }
        catch
        {
            return false;
        }
    }
}
