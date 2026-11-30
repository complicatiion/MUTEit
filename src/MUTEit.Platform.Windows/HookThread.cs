using System.Collections.Concurrent;
using MUTEit.Core.Diagnostics;

namespace MUTEit.Platform.Windows;

/// <summary>
/// Own thread with a Win32 message loop for the low-level hooks of the tray. Windows calls a hook on the thread that
/// installed it; on the UI thread a slow moment (menu, icon rendering, a COM call) could exceed LowLevelHooksTimeout
/// and Windows would silently remove the hook. On this thread nothing else runs, so the hotkey stays reliable.
/// </summary>
public sealed class HookThread : IDisposable
{
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private bool _disposed;

    public HookThread(string name)
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _ready.Wait();
    }

    public bool IsCurrent => Environment.CurrentManagedThreadId == _thread.ManagedThreadId;

    /// <summary>Runs <paramref name="action"/> on the hook thread and waits for it (at most 3 s).</summary>
    public void Invoke(Action action)
    {
        if (IsCurrent)
        {
            action();
            return;
        }

        using var done = new ManualResetEventSlim();
        Exception? error = null;
        Post(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });

        if (!done.Wait(TimeSpan.FromSeconds(3)))
        {
            AppLog.Warn("hook thread did not answer within 3 s");
            return;
        }

        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    public void Post(Action action)
    {
        if (_disposed)
        {
            return;
        }

        _queue.Enqueue(action);
        NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_APP_RUN, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }

    private void Loop()
    {
        _threadId = NativeMethods.GetCurrentThreadId();

        // Creates the message queue before anybody posts to it.
        NativeMethods.PeekMessage(out _, IntPtr.Zero, 0, 0, NativeMethods.PM_NOREMOVE);
        _ready.Set();

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.hwnd == IntPtr.Zero && msg.message == NativeMethods.WM_APP_RUN)
            {
                Drain();
                continue;
            }

            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }

        Drain();
    }

    private void Drain()
    {
        while (_queue.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                AppLog.Error("hook thread action failed", ex);
            }
        }
    }
}
