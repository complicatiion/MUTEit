using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MUTEit.Core.Diagnostics;

namespace MUTEit.Core.Settings;

/// <summary>
/// Loads and saves <see cref="MuteitSettings"/>.
/// Location: <c>%AppData%\MUTEit\settings.json</c>; portable mode (file <c>MUTEit.portable</c> next to the EXE):
/// <c>data\settings.json</c> next to the EXE.
/// Tray and settings window run as separate processes of the same EXE, so every change is a read-modify-write
/// under a named mutex (<see cref="Update"/>): each side only changes the values it owns.
/// </summary>
public sealed class SettingsStore
{
    public const string PortableMarker = "MUTEit.portable";
    private const string MutexName = @"Local\MUTEit.SettingsFile";

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <param name="directory">Settings folder; null = %AppData%\MUTEit (portable: data next to the EXE).</param>
    /// <param name="defaults">Machine defaults; null = %ProgramData%\MUTEit\defaults.json for the default folder (not portable).</param>
    public SettingsStore(string? directory = null, MachineDefaults? defaults = null)
    {
        Directory = directory ?? DefaultDirectory();
        FilePath = Path.Combine(Directory, "settings.json");
        Defaults = defaults ?? (directory is null && !IsPortable ? MachineDefaults.Load() : MachineDefaults.Empty);
    }

    public string Directory { get; }

    /// <summary>Start values and locked settings of the machine (terminal server).</summary>
    public MachineDefaults Defaults { get; }

    /// <summary>The user already has a settings file (installer: check boxes are only start values).</summary>
    public bool Exists => File.Exists(FilePath);

    public string FilePath { get; }

    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarker));

    public static string DefaultDirectory() => IsPortable
        ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MUTEit");

    public MuteitSettings Load() => WithLock(LoadUnlocked);

    public static string Serialize(MuteitSettings settings) => JsonSerializer.Serialize(settings, Json);

    /// <summary>Parses settings JSON (import); throws <see cref="JsonException"/> / <see cref="FormatException"/> on invalid content.</summary>
    public static MuteitSettings Parse(string json) =>
        (JsonSerializer.Deserialize<MuteitSettings>(json, Json) ?? throw new FormatException("empty settings")).Normalize();

    /// <summary>
    /// Export file: everything except transient state (overlay position, update check bookkeeping).
    /// </summary>
    public static string Export(MuteitSettings settings)
    {
        var copy = settings.Clone();
        copy.OverlayX = null;
        copy.OverlayY = null;
        copy.LastUpdateCheck = null;
        copy.NotifiedVersion = null;
        copy.LatestVersion = null;
        copy.LatestReleaseUrl = null;
        return Serialize(copy);
    }

    /// <summary>Replaces the settings with an imported file (keeps the autostart marker and the overlay position).</summary>
    public MuteitSettings Import(string json)
    {
        var imported = Parse(json);
        return WithLock(() =>
        {
            var current = LoadUnlocked();
            imported.AutostartInitialized = current.AutostartInitialized;
            imported.OverlayX = current.OverlayX;
            imported.OverlayY = current.OverlayY;
            Defaults.Enforce(imported).Normalize();
            SaveUnlocked(imported);
            return imported;
        });
    }

    /// <summary>Back to defaults; "Start with Windows" (registry) is not touched and not switched on again.</summary>
    public MuteitSettings Reset() => WithLock(() =>
    {
        var fresh = Defaults.Start.Clone();
        fresh.AutostartInitialized = true;
        Defaults.Enforce(fresh).Normalize();
        SaveUnlocked(fresh);
        return fresh;
    });

    /// <summary>Reads the current file, applies <paramref name="change"/> and writes it back – atomically for both processes.</summary>
    public MuteitSettings Update(Action<MuteitSettings> change) => WithLock(() =>
    {
        var settings = LoadUnlocked();
        change(settings);
        Defaults.Enforce(settings).Normalize();
        SaveUnlocked(settings);
        return settings;
    });

    /// <summary>Copy of the last file that loaded fine (written before every save).</summary>
    public string BackupPath => FilePath + ".bak";

    private MuteitSettings LoadUnlocked()
    {
        if (!File.Exists(FilePath))
        {
            return Defaults.Enforce(Defaults.Start.Clone()).Normalize();
        }

        if (TryRead(FilePath) is { } loaded)
        {
            return Defaults.Enforce(loaded);
        }

        // Damaged (e.g. empty after a power cut): keep it for the user, then fall back to the last good copy.
        TryBackupDamaged();
        if (TryRead(BackupPath) is { } backup)
        {
            AppLog.Warn("settings.json was damaged – restored the last good copy (settings.json.bak)");
            return Defaults.Enforce(backup);
        }

        AppLog.Warn("settings.json was damaged – started with the defaults (copy: settings.json.damaged)");
        return Defaults.Enforce(Defaults.Start.Clone()).Normalize();
    }

    private static MuteitSettings? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = ReadShared(path);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<MuteitSettings>(json, Json)?.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Reads while a virus scanner or backup tool may have the file open; retries a few times.</summary>
    private static string ReadShared(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(25 * (attempt + 1));
            }
        }
    }

    /// <summary>
    /// Atomic and durable: write a temp file, flush it to the disk, keep the previous file as .bak, then replace.
    /// A power cut can never leave an empty settings.json behind. Retries while another program holds the file.
    /// </summary>
    private void SaveUnlocked(MuteitSettings settings)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var temp = FilePath + ".tmp";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Json));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(FilePath) && TryRead(FilePath) is not null)
                {
                    File.Copy(FilePath, BackupPath, overwrite: true);
                }

                File.Move(temp, FilePath, overwrite: true);
                return;
            }
            catch (IOException ex) when (attempt < 4)
            {
                AppLog.Warn($"settings.json busy, retry {attempt + 1}", ex);
                Thread.Sleep(40 * (attempt + 1));
            }
        }
    }

    private void TryBackupDamaged()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                File.Copy(FilePath, FilePath + ".damaged", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }

    private static T WithLock<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, MutexName);
        var owned = false;
        try
        {
            try
            {
                owned = mutex.WaitOne(TimeSpan.FromSeconds(3));
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }

            return action();
        }
        finally
        {
            if (owned)
            {
                mutex.ReleaseMutex();
            }
        }
    }
}
