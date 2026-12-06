using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace BeeXFlow.Services;

public static class ThemeManager
{
    public static string CurrentMode { get; private set; } = "System"; // "System", "Light", "Dark"
    public static bool IsDark { get; private set; }
    public static event Action? ThemeChanged;

    private static bool _listeningSystem;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static bool IsWindowsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i) return i == 0;
        }
        catch { }
        return false;
    }

    public static void EnsureSystemThemeListener()
    {
        if (_listeningSystem) return;
        _listeningSystem = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General &&
                string.Equals(CurrentMode, "System", StringComparison.OrdinalIgnoreCase))
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme("System"));
            }
        };
    }

    public static string NormalizeMode(string? mode)
    {
        if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
        if (string.Equals(mode, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
        return "System";
    }

    public static string GetNextMode(string? currentMode) => NormalizeMode(currentMode) switch
    {
        "System" => "Light",
        "Light" => "Dark",
        _ => "System"
    };

    public static void ApplyTheme(string? themeMode)
    {
        EnsureSystemThemeListener();
        CurrentMode = NormalizeMode(themeMode);
        bool dark = CurrentMode switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsWindowsSystemDark()
        };
        IsDark = dark;

        var res = System.Windows.Application.Current?.Resources;
        if (res == null) return;

        void SetBrush(string key, string hex)
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            res[key] = brush;
        }

        if (dark)
        {
            SetBrush("BgDeepBrush", "#181B22");
            SetBrush("BgSidebarBrush", "#14171D");
            SetBrush("BgCardBrush", "#1F242E");
            SetBrush("BgCardHoverBrush", "#272D3A");
            SetBrush("BgInputBrush", "#171B23");
            SetBrush("BgHeaderBrush", "#1B2029");
            SetBrush("BgRowAltBrush", "#1C212B");
            SetBrush("BgSelectBrush", "#243754");
            SetBrush("BgHoverBrush", "#252C3A");
            SetBrush("BgNavHoverBrush", "#212734");
            SetBrush("BgNavCheckedBrush", "#22334D");
            SetBrush("FgNavCheckedBrush", "#8AB8F8");
            SetBrush("BgBadgePrimaryBrush", "#203048");
            SetBrush("FgBadgePrimaryBrush", "#8CC4F5");
            SetBrush("BgBadgeSubtleBrush", "#262C38");
            SetBrush("BgSuccessBadgeBrush", "#1C3227");
            SetBrush("FgSuccessBadgeBrush", "#6FD09C");
            SetBrush("BgInfoPanelBrush", "#1B2638");
            SetBrush("BorderInfoBrush", "#335484");
            SetBrush("BgWarnBannerBrush", "#2E2819");
            SetBrush("BorderWarnBannerBrush", "#8C6D23");
            SetBrush("FgWarnBannerBrush", "#E7C973");
            SetBrush("BgUuBtnBrush", "#2A243B");
            SetBrush("BorderUuBtnBrush", "#5B4A8A");
            SetBrush("FgUuBtnBrush", "#C7B8F5");
            SetBrush("BorderSubtleBrush", "#2C3342");
            SetBrush("BorderInputBrush", "#374054");
            SetBrush("BorderHoverBrush", "#4B566E");
            SetBrush("ScrollThumbBrush", "#3A4458");
            SetBrush("ScrollThumbHoverBrush", "#515E78");
            SetBrush("ScrollThumbDragBrush", "#667696");
            SetBrush("ToggleTrackOffBrush", "#3A4356");
            SetBrush("TextPrimaryBrush", "#D8DEE9");
            SetBrush("TextSecondaryBrush", "#8E98AA");
            SetBrush("NavTextBrush", "#B4BED0");
            SetBrush("AccentBlueBrush", "#2E6FD9");
            SetBrush("AccentGreenBrush", "#1F9D55");
            SetBrush("AccentRedBrush", "#C93B3B");
            SetBrush("AccentLinkBrush", "#7FB2F5");
            SetBrush("CaptionHoverBrush", "#282F3D");
        }
        else
        {
            SetBrush("BgDeepBrush", "#F3F5F9");
            SetBrush("BgSidebarBrush", "#EAEEF5");
            SetBrush("BgCardBrush", "#FFFFFF");
            SetBrush("BgCardHoverBrush", "#E8EDF5");
            SetBrush("BgInputBrush", "#FFFFFF");
            SetBrush("BgHeaderBrush", "#F1F5F9");
            SetBrush("BgRowAltBrush", "#F8FAFC");
            SetBrush("BgSelectBrush", "#DBEAFE");
            SetBrush("BgHoverBrush", "#EFF6FF");
            SetBrush("BgNavHoverBrush", "#DFE6F0");
            SetBrush("BgNavCheckedBrush", "#DBEAFE");
            SetBrush("FgNavCheckedBrush", "#0067C0");
            SetBrush("BgBadgePrimaryBrush", "#E0F2FE");
            SetBrush("FgBadgePrimaryBrush", "#0369A1");
            SetBrush("BgBadgeSubtleBrush", "#F1F5F9");
            SetBrush("BgSuccessBadgeBrush", "#DCFCE7");
            SetBrush("FgSuccessBadgeBrush", "#15803D");
            SetBrush("BgInfoPanelBrush", "#F0F7FF");
            SetBrush("BorderInfoBrush", "#60A5FA");
            SetBrush("BgWarnBannerBrush", "#FEF9C3");
            SetBrush("BorderWarnBannerBrush", "#EAB308");
            SetBrush("FgWarnBannerBrush", "#854D0E");
            SetBrush("BgUuBtnBrush", "#EDE9FE");
            SetBrush("BorderUuBtnBrush", "#8B5CF6");
            SetBrush("FgUuBtnBrush", "#5B21B6");
            SetBrush("BorderSubtleBrush", "#D5DCE6");
            SetBrush("BorderInputBrush", "#CBD5E1");
            SetBrush("BorderHoverBrush", "#94A3B8");
            SetBrush("ScrollThumbBrush", "#BCC6D6");
            SetBrush("ScrollThumbHoverBrush", "#8E9DB5");
            SetBrush("ScrollThumbDragBrush", "#64748B");
            SetBrush("ToggleTrackOffBrush", "#CBD5E1");
            SetBrush("TextPrimaryBrush", "#0F172A");
            SetBrush("TextSecondaryBrush", "#475569");
            SetBrush("NavTextBrush", "#334155");
            SetBrush("AccentBlueBrush", "#0067C0");
            SetBrush("AccentGreenBrush", "#16A34A");
            SetBrush("AccentRedBrush", "#DC2626");
            SetBrush("AccentLinkBrush", "#0067C0");
            SetBrush("CaptionHoverBrush", "#DDE3EE");
        }

        foreach (Window win in System.Windows.Application.Current!.Windows)
        {
            ApplyWindowTitleBar(win);
        }

        ThemeChanged?.Invoke();
    }

    public static void ApplyWindowTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int useDark = IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch { }
    }
}
