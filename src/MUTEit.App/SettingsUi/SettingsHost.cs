using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using MUTEit.Core.Diagnostics;
using MUTEit.Core.Localization;
using MUTEit.Core.Settings;
using MUTEit.Platform.Windows;

namespace MUTEit.App.SettingsUi;

/// <summary>
/// Settings mode (<c>MUTEit.exe --settings</c>): one window, single instance, ends with the window.
/// <para>Never stays alive without a window: an error while starting is logged, shown in a plain error box and ends
/// the process; a start that shows no window within 20 s ends as well. Otherwise the mutex of a broken process would
/// keep every later "Settings…" click from opening a window.</para>
/// </summary>
internal static class SettingsHost
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);
    private static volatile bool _opened;
    private static int _failed;

    /// <summary>The main window was shown (from now on UI errors are logged and the window stays open).</summary>
    public static void MarkOpened() => _opened = true;

    public static int Run(string[] args)
    {
        using var mutex = new Mutex(true, Program.SettingsMutexName, out var createdNew);
        if (!createdNew)
        {
            // Already open (or starting): bring the existing window to the front.
            if (EventWaitHandle.TryOpenExisting(Program.SettingsShowEventName, out var existing))
            {
                Shell.AllowAnyForeground();
                using (existing)
                {
                    existing.Set();
                }
            }

            return 0;
        }

        AppLog.ProcessKind = "settings";
        try
        {
            var settings = new SettingsStore().Load();
            AppLog.Configure(SettingsStore.DefaultDirectory(), settings.LogEnabled);
            Loc.SetLanguage(settings.Language);
        }
        catch (Exception ex)
        {
            AppLog.Configure(SettingsStore.DefaultDirectory(), false);
            AppLog.Warn("settings could not be read before start", ex);
        }

        AppLog.Info("settings window start");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                Fail("settings window: unhandled exception", ex, exit: false);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("settings window: unobserved task exception", e.Exception);
            e.SetObserved();
        };

        // Own taskbar button, separate from the taskbar switch of the tray.
        Shell.SetProcessAppId(Shell.AppId);

        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Program.SettingsShowEventName);
        var watcher = new Thread(() =>
        {
            try
            {
                while (show.WaitOne())
                {
                    Dispatcher.UIThread.Post(BringToFront);
                }
            }
            catch (ObjectDisposedException)
            {
                // window closed, process is ending
            }
        })
        {
            IsBackground = true,
            Name = "MUTEit.SettingsShow",
        };

        // Watchdog: no window after 20 s = the start hangs; end it so the next click can start a fresh window.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(StartTimeout);

            // Not after a reported start error: its error box stays until the user closes it.
            if (!_opened && Volatile.Read(ref _failed) == 0)
            {
                Fail("settings window: no window after 20 s", new TimeoutException("The settings window did not open."), exit: true);
            }
        })
        {
            IsBackground = true,
            Name = "MUTEit.SettingsWatchdog",
        };
        watchdog.Start();

        try
        {
            // Start listening only after Avalonia is set up, so the dispatcher is initialised on the UI thread.
            return BuildAvaloniaApp()
                .AfterSetup(_ =>
                {
                    Dispatcher.UIThread.UnhandledException += (_, e) =>
                    {
                        if (_opened)
                        {
                            // A failing handler in the open window is logged and the window stays (no lost settings).
                            AppLog.Fatal("settings window: UI exception", e.Exception);
                            e.Handled = true;
                        }
                        else
                        {
                            // While starting there is nothing to keep: report and end.
                            Fail("settings window: start failed", e.Exception, exit: true);
                        }
                    };
                    watcher.Start();
                })
                .StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
        }
        catch (Exception ex)
        {
            Fail("settings window: start failed", ex, exit: false);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<SettingsApp>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();

    /// <summary>Logs (always), shows one plain error box with the reason and the log path, optionally ends the process.</summary>
    private static void Fail(string message, Exception ex, bool exit)
    {
        AppLog.Fatal(message, ex);
        if (Interlocked.Exchange(ref _failed, 1) == 0 && !_opened)
        {
            var details = $"{ex.GetType().Name}: {ex.Message}";
            var log = AppLog.FilePath is { } path ? Environment.NewLine + Environment.NewLine + Loc.F("SettingsStartErrorLog", path) : string.Empty;
            SystemState.ErrorBox("MUTEit", Loc.T("SettingsStartError") + Environment.NewLine + Environment.NewLine + details + log);
        }

        if (exit)
        {
            Environment.Exit(2);
        }
    }

    private static void BringToFront()
    {
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            if (!window.IsVisible)
            {
                window.Show();
            }

            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
            window.Topmost = true;
            window.Topmost = false;
        }
    }
}
