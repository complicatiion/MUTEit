using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using MUTEit.Core.Diagnostics;

namespace MUTEit.Core.Settings;

/// <summary>
/// Machine-wide start values for all users (terminal server, Citrix): <c>%ProgramData%\MUTEit\defaults.json</c>.
/// <code>
/// {
///   "Settings": { "Mode": "PushToTalk", "OverlayEnabled": true },
///   "Locked":   [ "Mode" ]
/// }
/// </code>
/// <list type="bullet">
/// <item><c>Settings</c>: start values of a user without settings file (same names as settings.json).</item>
/// <item><c>Locked</c>: settings that always come from this file; the settings window shows them disabled.</item>
/// </list>
/// The installer writes the file once (system-wide install, check boxes = start values). Ignored in portable mode.
/// </summary>
public sealed class MachineDefaults
{
    public const string FileName = "defaults.json";

    private static readonly Dictionary<string, PropertyInfo> Properties = typeof(MuteitSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p is { CanRead: true, CanWrite: true })
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Never locked or preset: per-user state, not a choice.</summary>
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(MuteitSettings.Version), nameof(MuteitSettings.AutostartInitialized), nameof(MuteitSettings.LastUpdateCheck),
        nameof(MuteitSettings.OverlayX), nameof(MuteitSettings.OverlayY), nameof(MuteitSettings.NotifiedVersion),
        nameof(MuteitSettings.LatestVersion), nameof(MuteitSettings.LatestReleaseUrl),
    };

    private MachineDefaults(MuteitSettings start, IReadOnlySet<string> locked)
    {
        Start = start;
        Locked = locked;
    }

    public static MachineDefaults Empty { get; } = new(new MuteitSettings().Normalize(), new HashSet<string>());

    public static string DefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MUTEit");

    /// <summary>Start settings of a new user (code defaults overridden by the file).</summary>
    public MuteitSettings Start { get; }

    /// <summary>Locked setting names (property names of <see cref="MuteitSettings"/>).</summary>
    public IReadOnlySet<string> Locked { get; }

    public bool IsLocked(string name) => Locked.Contains(name);

    /// <summary>Reads the file; missing or broken file = <see cref="Empty"/> (never throws).</summary>
    public static MachineDefaults Load(string? directory = null)
    {
        var path = Path.Combine(directory ?? DefaultDirectory(), FileName);
        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            AppLog.Warn($"{path} ignored", ex);
            return Empty;
        }
    }

    public static MachineDefaults Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("object expected");
        var start = root["Settings"] is JsonObject settings
            ? settings.Deserialize<MuteitSettings>(SettingsStore.Json) ?? new MuteitSettings()
            : new MuteitSettings();

        // A preset written by the installer belongs to the current settings version (no migration of old defaults).
        start.Version = MuteitSettings.CurrentVersion;
        var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root["Locked"] is JsonArray names)
        {
            foreach (var name in names.Select(n => n?.GetValue<string>()))
            {
                if (name is not null && Properties.TryGetValue(name, out var property) && !Excluded.Contains(property.Name))
                {
                    locked.Add(property.Name);
                }
            }
        }

        return new MachineDefaults(start.Normalize(), locked);
    }

    /// <summary>Copies the locked values into <paramref name="settings"/> (after load, before save, after import).</summary>
    public MuteitSettings Enforce(MuteitSettings settings)
    {
        foreach (var name in Locked)
        {
            var property = Properties[name];
            property.SetValue(settings, property.GetValue(Start));
        }

        return settings;
    }

    /// <summary>
    /// Writes the file with the given start values, only when it does not exist yet (installer: first install;
    /// an edited file is never overwritten). Returns true when it was written.
    /// </summary>
    public static bool WriteIfMissing(string directory, Action<JsonObject> fill)
    {
        var path = Path.Combine(directory, FileName);
        if (File.Exists(path))
        {
            return false;
        }

        var settings = new JsonObject();
        fill(settings);
        var root = new JsonObject { ["Settings"] = settings, ["Locked"] = new JsonArray() };
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }
}
