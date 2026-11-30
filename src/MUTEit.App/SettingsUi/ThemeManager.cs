using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using MUTEit.Core.Settings;
using MUTEit.Core.Theme;
using MUTEit.Platform.Windows;

namespace MUTEit.App.SettingsUi;

/// <summary>
/// Theme of the settings window:
/// <list type="bullet">
/// <item>Mica Dark (default) / Mica Light: Windows 11 neutral greys. With "Transparency effects" on (off by default)
/// the window gets the real Mica backdrop and the surfaces become translucent layers on it.</item>
/// <item>Dark / Light: MUTEit graphite (Theme/Colors.axaml). "Like Windows": dark / light after the Windows app mode.</item>
/// </list>
/// Accent (Teal or Windows accent) and the Mica surfaces are written into the application resources, which take
/// precedence over the defaults of Theme/Colors.axaml; the Fluent palettes get the same accent.
/// </summary>
internal static class ThemeManager
{
    public static AccentSet? Current { get; private set; }

    public static bool IsDark { get; private set; } = true;

    /// <summary>Surface keys a Mica theme overrides (removed again for the graphite themes).</summary>
    private static readonly string[] SurfaceKeys =
    [
        "BrushBgApp", "BrushBgSidebar", "BrushSurfaceCard", "BrushSurfaceRaised", "BrushSurfaceHover", "BrushBorder",
        "BrushHero", "BrushHighlight", "BrushTextPrimary", "BrushTextSecondary", "BrushTextDisabled",
    ];

    /// <summary>The real Mica backdrop is used: Mica theme + transparency switch + Windows 11.</summary>
    public static bool UsesBackdrop(MuteitSettings settings) =>
        settings.Theme.IsMica() && settings.Transparency && SystemState.IsWindows11;

    public static void Apply(MuteitSettings settings)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        IsDark = SystemState.IsDark(settings.Theme);
        app.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;

        var accent = SystemState.Accent(settings);
        Current = accent;
        var resources = app.Resources;
        ApplySurfaces(resources, settings);
        ApplyPopups(resources, settings, accent);
        resources["BrushAccent"] = Brush(accent.Accent);
        resources["BrushAccentHover"] = Brush(accent.Hover);
        resources["BrushAccentPressed"] = Brush(accent.Pressed);
        resources["BrushAccentSoft"] = Brush(accent.Soft);
        resources["BrushOnAccent"] = Brush(accent.OnAccent);

        // State card "live": MUTEit Teal like the tray (dark / light variant) or the accent.
        var live = settings.StatusAccent ? accent.Accent : IsDark ? AccentRules.Live : AccentRules.LiveOnLight;
        resources["BrushLive"] = Brush(live);
        resources["BrushLiveSoft"] = new SolidColorBrush(Color.FromArgb(0x33, live.R, live.G, live.B));

        // Fluent controls: knob and check glyph on the accent in the "text on accent" colour (never white on Teal).
        var onAccent = Brush(accent.OnAccent);
        foreach (var key in new[]
                 {
                     "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
                     "RadioButtonCheckGlyphFill", "CheckBoxCheckGlyphForegroundChecked",
                     "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed",
                 })
        {
            resources[key] = onAccent;
        }

        foreach (var fluent in app.Styles.OfType<FluentTheme>())
        {
            foreach (var palette in fluent.Palettes.Values)
            {
                palette.Accent = ToColor(accent.Accent);
            }
        }
    }

    /// <summary>
    /// Drop-downs, tooltips and context menus in the colours of the design (like the tray menu): solid, because a popup
    /// is an own window that would be cut at the window edge with a backdrop. Selected item: soft accent.
    /// </summary>
    private static void ApplyPopups(IResourceDictionary resources, MuteitSettings settings, AccentSet accent)
    {
        var (background, hover, border, text) = (settings.Theme.IsMica(), IsDark) switch
        {
            (true, true) => ("#2C2C2C", "#3A3A3A", "#454545", "#FFFFFF"),
            (true, false) => ("#F9F9F9", "#EBEBEB", "#E0E0E0", "#1B1B1B"),
            (false, true) => ("#1A1D23", "#2A2F38", "#343A45", "#ECEFF4"),
            _ => ("#F9FAFB", "#E4E7EB", "#D5D9E0", "#1A1D23"),
        };

        var bg = new SolidColorBrush(Color.Parse(background));
        var hv = new SolidColorBrush(Color.Parse(hover));
        var bd = new SolidColorBrush(Color.Parse(border));
        var fg = new SolidColorBrush(Color.Parse(text));
        var selected = Brush(accent.Soft);

        foreach (var key in new[] { "ComboBoxDropDownBackground", "ToolTipBackground", "MenuFlyoutPresenterBackground" })
        {
            resources[key] = bg;
        }

        foreach (var key in new[] { "ComboBoxDropDownBorderBrush", "ToolTipBorderBrush", "MenuFlyoutPresenterBorderBrush" })
        {
            resources[key] = bd;
        }

        foreach (var key in new[] { "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed", "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed" })
        {
            resources[key] = hv;
        }

        foreach (var key in new[] { "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed" })
        {
            resources[key] = selected;
        }

        foreach (var key in new[]
                 {
                     "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed",
                     "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed",
                     "ToolTipForeground", "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver",
                 })
        {
            resources[key] = fg;
        }
    }

    /// <summary>Mica backdrop of a window (see <see cref="UsesBackdrop"/>); otherwise the solid theme background.</summary>
    public static void ApplyBackdrop(Window window, MuteitSettings settings)
    {
        if (UsesBackdrop(settings))
        {
            window.TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
            window.Background = Brushes.Transparent;
        }
        else
        {
            window.TransparencyLevelHint = [WindowTransparencyLevel.None];
            window.ClearValue(Window.BackgroundProperty);
        }
    }

    /// <summary>
    /// Mica themes: Windows 11 greys, solid or (backdrop) as translucent layers like the Windows 11 controls
    /// (cards ≈ 5 % white on dark / 70 % white on light). Graphite themes: the overrides are removed.
    /// </summary>
    private static void ApplySurfaces(IResourceDictionary resources, MuteitSettings settings)
    {
        foreach (var key in SurfaceKeys)
        {
            resources.Remove(key);
        }

        if (!settings.Theme.IsMica())
        {
            return;
        }

        var backdrop = UsesBackdrop(settings);
        (string Key, string Solid, string Layer)[] palette = IsDark
            ?
            [
                ("BrushBgApp", "#202020", "#00000000"),
                ("BrushBgSidebar", "#1C1C1C", "#00000000"),
                ("BrushSurfaceCard", "#2B2B2B", "#0DFFFFFF"),
                ("BrushHero", "#2B2B2B", "#0DFFFFFF"),
                ("BrushSurfaceRaised", "#323232", "#14FFFFFF"),
                ("BrushSurfaceHover", "#3A3A3A", "#1FFFFFFF"),
                ("BrushBorder", "#3A3A3A", "#1AFFFFFF"),
                ("BrushHighlight", "#FFFFFF", "#FFFFFF"),
                ("BrushTextPrimary", "#FFFFFF", "#FFFFFF"),
                ("BrushTextSecondary", "#C5C5C5", "#C5C5C5"),
                ("BrushTextDisabled", "#7A7A7A", "#7A7A7A"),
            ]
            :
            [
                ("BrushBgApp", "#F3F3F3", "#00000000"),
                ("BrushBgSidebar", "#EEEEEE", "#00000000"),
                ("BrushSurfaceCard", "#FBFBFB", "#B3FFFFFF"),
                ("BrushHero", "#FBFBFB", "#B3FFFFFF"),
                ("BrushSurfaceRaised", "#FFFFFF", "#D9FFFFFF"),
                ("BrushSurfaceHover", "#EAEAEA", "#0F000000"),
                ("BrushBorder", "#E0E0E0", "#14000000"),
                ("BrushHighlight", "#1B1B1B", "#1B1B1B"),
                ("BrushTextPrimary", "#1B1B1B", "#1B1B1B"),
                ("BrushTextSecondary", "#5D5D5D", "#5D5D5D"),
                ("BrushTextDisabled", "#A0A0A0", "#A0A0A0"),
            ];

        foreach (var (key, solid, layer) in palette)
        {
            resources[key] = new SolidColorBrush(Color.Parse(backdrop ? layer : solid));
        }
    }

    private static SolidColorBrush Brush(Rgb color) => new(ToColor(color));

    private static Color ToColor(Rgb color) => Color.FromRgb(color.R, color.G, color.B);
}
