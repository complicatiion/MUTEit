using System.Runtime.InteropServices;
using Microsoft.Win32;
using MUTEit.Core.Settings;
using MUTEit.Core.Theme;

namespace MUTEit.Platform.Windows;

/// <summary>Read-only checks of the Windows environment (theme, accent, version).</summary>
public static class SystemState
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Windows 11 (build 22000+): Mica, rounded corners.</summary>
    public static bool IsWindows11 => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>Light taskbar ("Choose your default Windows mode" = Light) → dark tray glyph.</summary>
    public static bool IsTaskbarLight() => ReadDword(PersonalizeKey, "SystemUsesLightTheme") == 1;

    /// <summary>Light app mode ("Choose your default app mode" = Light).</summary>
    public static bool IsAppsLight() => ReadDword(PersonalizeKey, "AppsUseLightTheme") == 1;

    /// <summary>Resolves <see cref="ThemeMode.System"/> to dark / light.</summary>
    public static bool IsDark(ThemeMode mode) => mode switch
    {
        ThemeMode.Light or ThemeMode.MicaLight => false,
        ThemeMode.System => !IsAppsLight(),
        _ => true,
    };

    /// <summary>Windows accent colour (DWM "AccentColor", stored as 0xAABBGGRR); null when not readable.</summary>
    public static Rgb? WindowsAccent()
    {
        if (ReadDword(@"Software\Microsoft\Windows\DWM", "AccentColor") is not { } abgr)
        {
            return null;
        }

        var value = unchecked((uint)abgr);
        return new Rgb((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));
    }

    /// <summary>Accent colours for the current settings (Teal, or the Windows accent unless it is red-like).</summary>
    public static AccentSet Accent(MuteitSettings settings) =>
        AccentRules.Resolve(WindowsAccent(), settings.UseWindowsAccent, IsDark(settings.Theme));

    /// <summary>
    /// Screen covered by a full-screen window right now (game, video, browser F11, slide show), or null.
    /// <see cref="FullscreenInfo.All"/> = presentation mode (Windows "Presentation settings"): every screen.
    /// </summary>
    public static FullscreenInfo? Fullscreen()
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0 && state == 4)
        {
            return new FullscreenInfo(true, default);
        }

        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || IsShellWindow(hwnd) || !NativeMethods.GetWindowRect(hwnd, out var window))
        {
            return null;
        }

        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONULL);
        var info = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return null;
        }

        var m = info.rcMonitor;
        var covers = window.Left <= m.Left && window.Top <= m.Top && window.Right >= m.Right && window.Bottom >= m.Bottom;
        return covers ? new FullscreenInfo(false, new ScreenRect(m.Left, m.Top, m.Right, m.Bottom)) : null;
    }

    private static bool IsShellWindow(IntPtr hwnd)
    {
        var name = new System.Text.StringBuilder(64);
        _ = NativeMethods.GetClassName(hwnd, name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>Plain Win32 error box (works when the UI framework itself failed to start).</summary>
    public static void ErrorBox(string caption, string text) =>
        NativeMethods.MessageBox(IntPtr.Zero, text, caption, NativeMethods.MB_ICONERROR | NativeMethods.MB_SETFOREGROUND);

    /// <summary>Windows "Animation effects" (Accessibility › Visual effects); off = no moving text.</summary>
    public static bool AnimationsEnabled() =>
        !NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) || on;

    /// <summary>Rounded corners for a popup window (tray menu) on Windows 11; ignored on Windows 10.</summary>
    public static void RoundCorners(IntPtr hwnd, bool small = false, Rgb? border = null)
    {
        if (hwnd == IntPtr.Zero || !IsWindows11)
        {
            return;
        }

        var preference = small ? NativeMethods.DWMWCP_ROUNDSMALL : NativeMethods.DWMWCP_ROUND;
        _ = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        if (border is { } c)
        {
            // COLORREF 0x00BBGGRR: Windows 11 draws the 1 px frame of the rounded window in the theme colour.
            var colorRef = c.R | (c.G << 8) | (c.B << 16);
            _ = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
        }
    }

    private static int? ReadDword(string key, string name)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(key);
            return k?.GetValue(name) is int value ? value : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}

/// <summary>Monitor rectangle in physical pixels.</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>Result of <see cref="SystemState.Fullscreen"/>: <see cref="All"/> = presentation mode, else the covered screen.</summary>
public readonly record struct FullscreenInfo(bool All, ScreenRect Screen);
