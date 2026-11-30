using System.Text.Json.Nodes;

namespace MUTEit.Core.Settings;

/// <summary>
/// Installer check boxes as start values: <c>--setup-defaults autostart=1 overlay=0 taskbar=0 transparency=1 accent=1</c>.
/// Applied only when nothing exists yet (first install) – later changes in the settings window are never overwritten.
/// </summary>
public static class InstallerDefaults
{
    /// <summary>Check box name → settings property.</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["autostart"] = nameof(MuteitSettings.AutostartDefault),
        ["overlay"] = nameof(MuteitSettings.OverlayEnabled),
        ["taskbar"] = nameof(MuteitSettings.TaskbarButton),
        ["transparency"] = nameof(MuteitSettings.Transparency),
        ["accent"] = nameof(MuteitSettings.UseWindowsAccent),
    };

    /// <summary>Reads <c>name=0|1</c> arguments; unknown names are ignored.</summary>
    public static IReadOnlyDictionary<string, bool> Parse(IEnumerable<string> args)
    {
        var values = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var arg in args)
        {
            var parts = arg.Split('=', 2);
            if (parts.Length == 2 && Names.ContainsKey(parts[0].Trim()))
            {
                values[parts[0].Trim()] = parts[1].Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes";
            }
        }

        return values;
    }

    /// <summary>Start values into new user settings.</summary>
    public static void Apply(MuteitSettings settings, IReadOnlyDictionary<string, bool> values)
    {
        foreach (var (name, on) in values)
        {
            typeof(MuteitSettings).GetProperty(Names[name])!.SetValue(settings, on);
        }
    }

    /// <summary>Start values into a new machine defaults file (<see cref="MachineDefaults"/>).</summary>
    public static void Fill(JsonObject settings, IReadOnlyDictionary<string, bool> values)
    {
        foreach (var (name, on) in values)
        {
            settings[Names[name]] = on;
        }
    }
}
