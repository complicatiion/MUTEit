using System.Diagnostics;
using System.Text;

namespace MUTEit.Core.Diagnostics;

/// <summary>
/// Small file log shared by tray and settings window: <c>muteit.log</c> in the settings folder.
/// <list type="bullet">
/// <item>Info / warnings only while the "Write log" switch is on (<see cref="Enabled"/>, off by default).</item>
/// <item>Crashes (<see cref="Fatal"/>) are always written, so a crash can still be reported.</item>
/// <item>Rotation: above 1 MB the file becomes <c>muteit.1.log</c> (one old file is kept).</item>
/// </list>
/// Never throws: logging must not be able to take MUTEit down.
/// </summary>
public static class AppLog
{
    public const string FileName = "muteit.log";
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _directory;

    /// <summary>Info and warnings are written (the "Write log" switch).</summary>
    public static bool Enabled { get; private set; }

    public static string? FilePath => _directory is null ? null : Path.Combine(_directory, FileName);

    public static void Configure(string directory, bool enabled)
    {
        _directory = directory;
        Enabled = enabled;
    }

    public static void Info(string message)
    {
        if (Enabled)
        {
            Write("INFO ", message);
        }
    }

    public static void Warn(string message, Exception? ex = null)
    {
        if (Enabled)
        {
            Write("WARN ", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Handled error: with the switch on including the stack trace.</summary>
    public static void Error(string message, Exception ex)
    {
        if (Enabled)
        {
            Write("ERROR", $"{message}{Environment.NewLine}{ex}");
        }
    }

    /// <summary>Unhandled exception / crash: always written.</summary>
    public static void Fatal(string message, Exception ex) => Write("FATAL", $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        if (_directory is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, FileName);
                Rotate(path);
                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {level} [{Environment.ProcessId}:{ProcessKind}] {message}{Environment.NewLine}";

                // Tray and settings window may write at the same time: share the file, retry briefly when it is busy.
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        var bytes = Encoding.UTF8.GetBytes(line);
                        stream.Write(bytes, 0, bytes.Length);
                        return;
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        Thread.Sleep(15);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"MUTEit log failed: {ex.Message}");
        }
    }

    private static void Rotate(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < MaxBytes)
        {
            return;
        }

        try
        {
            File.Move(path, Path.Combine(info.DirectoryName ?? string.Empty, "muteit.1.log"), overwrite: true);
        }
        catch (IOException)
        {
            // the other process rotates right now
        }
    }

    /// <summary>"tray" or "settings" – set once by the entry point.</summary>
    public static string ProcessKind { get; set; } = "app";
}
