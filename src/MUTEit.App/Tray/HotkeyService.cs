using System.ComponentModel;
using MUTEit.Core.Diagnostics;
using MUTEit.Core.Input;
using MUTEit.Core.Settings;
using MUTEit.Platform.Windows;

namespace MUTEit.App.Tray;

/// <summary>
/// Global hotkey of the tray: low-level hooks (<see cref="InputHook"/>) + <see cref="HotkeyMatcher"/>.
/// <list type="bullet">
/// <item>Hooks and matcher live on an own thread (<see cref="HookThread"/>), so a busy UI thread can never make Windows
/// drop the hook. The callback only decides (match, swallow) and posts the action to the UI thread.</item>
/// <item>Watchdog (<see cref="CheckAlive"/>): when there was user input but no hook callback for a while, the hook is
/// installed again.</item>
/// </list>
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    /// <summary>Input newer than the last callback by more than this → the hook is considered dead.</summary>
    private const uint DeadAfterMs = 3000;

    private readonly SynchronizationContext _ui;
    private readonly HookThread _thread = new("MUTEit.Hooks");
    private readonly InputHook _hook = new();
    private readonly HotkeyMatcher _matcher = new();

    /// <summary>Extra hotkeys: only mute / only unmute (press = action, in every mode).</summary>
    private readonly HotkeyMatcher _muteMatcher = new();
    private readonly HotkeyMatcher _unmuteMatcher = new();

    /// <summary>Safety net: a settings window that crashed while recording never sends "resume".</summary>
    private readonly System.Windows.Forms.Timer _suspendTimeout = new() { Interval = 60_000 };
    private volatile bool _suspended;
    private volatile bool _enabled;
    private bool _mouse;

    public HotkeyService(SynchronizationContext ui)
    {
        _ui = ui;
        _hook.Key = OnKey;
        _hook.MouseButton = OnMouseButton;
        _suspendTimeout.Tick += (_, _) => Suspend(false);
        HotkeyBinding.KeyNameResolver = InputHook.KeyName;
    }

    public event Action? Pressed;

    public event Action? Released;

    public event Action? MutePressed;

    public event Action? UnmutePressed;

    public bool IsActive => _enabled && _hook.IsInstalled && !_suspended;

    public bool IsSuspended => _suspended;

    /// <summary>Hotkey held down right now.</summary>
    public bool IsHeld => _matcher.IsActive;

    /// <summary>Last error when installing the hook, null = fine.</summary>
    public string? Error { get; private set; }

    public void Apply(MuteitSettings settings)
    {
        var wasHeld = false;
        _thread.Invoke(() =>
        {
            wasHeld = _matcher.IsActive;
            _matcher.Configure(settings.Hotkey, settings.IgnoreModifiers, settings.SuppressHotkey);
            _muteMatcher.Configure(settings.MuteHotkey, settings.IgnoreModifiers, settings.SuppressHotkey);
            _unmuteMatcher.Configure(settings.UnmuteHotkey, settings.IgnoreModifiers, settings.SuppressHotkey);
            HotkeyBinding?[] all = [settings.Hotkey, settings.MuteHotkey, settings.UnmuteHotkey];
            _enabled = all.Any(b => b is { IsValid: true });
            _mouse = all.Any(b => b?.IsMouse == true);
        });
        Install();
        if (wasHeld)
        {
            Released?.Invoke();
        }
    }

    /// <summary>The settings window records a new hotkey: stop reacting and swallowing.</summary>
    public void Suspend(bool suspend)
    {
        _suspended = suspend;
        _suspendTimeout.Stop();
        if (suspend)
        {
            _suspendTimeout.Start();
        }

        if (suspend && ResetMatcher())
        {
            Released?.Invoke();
        }
    }

    /// <summary>
    /// After resume from sleep / session unlock / lock: install the hooks again (Windows may have dropped them) and
    /// forget held keys (their key-up may never arrive).
    /// </summary>
    public void Reinstall()
    {
        if (ResetMatcher())
        {
            Released?.Invoke();
        }

        Install();
    }

    /// <summary>
    /// Watchdog (UI timer): there was keyboard / mouse input after the last hook callback → Windows removed the hook
    /// (LowLevelHooksTimeout) or another program broke the chain: install it again. A held hotkey is left alone.
    /// Returns the reason when it reinstalled, otherwise null.
    /// </summary>
    public string? CheckAlive()
    {
        if (!_enabled || _suspended || _matcher.IsActive || _muteMatcher.IsActive || _unmuteMatcher.IsActive)
        {
            return null;
        }

        if (!_hook.IsInstalled)
        {
            Install();
            return _hook.IsInstalled ? "not installed" : null;
        }

        var lastInput = InputHook.LastInputTick();
        var lastCallback = _hook.LastCallbackTick;

        // Only the keyboard is hooked: mouse input alone also moves "last input" – a needless reinstall costs nothing.
        var gap = unchecked((int)(lastInput - lastCallback));
        if (lastInput == 0 || gap <= DeadAfterMs)
        {
            return null;
        }

        Install();
        return $"no callback for {gap} ms";
    }

    public void Dispose()
    {
        _suspendTimeout.Dispose();
        _thread.Invoke(_hook.Dispose);
        _thread.Dispose();
        HotkeyBinding.KeyNameResolver = null;
    }

    private bool ResetMatcher()
    {
        var released = false;
        _thread.Invoke(() =>
        {
            released = _matcher.Reset();
            _muteMatcher.Reset();
            _unmuteMatcher.Reset();
        });
        return released;
    }

    private void Install()
    {
        try
        {
            _thread.Invoke(() =>
            {
                if (_enabled)
                {
                    _hook.Install(_mouse);
                }
                else
                {
                    _hook.Uninstall();
                }
            });
            Error = null;
        }
        catch (Win32Exception ex)
        {
            Error = ex.Message;
            AppLog.Warn("hotkey hook could not be installed", ex);
        }
    }

    // Hook thread ----------------------------------------------------------------------------------

    private bool OnKey(int vk, bool down)
    {
        if (_suspended || !_enabled)
        {
            return false;
        }

        return Dispatch(_matcher.OnKey(vk, down), _muteMatcher.OnKey(vk, down), _unmuteMatcher.OnKey(vk, down));
    }

    private bool OnMouseButton(int vk, bool down)
    {
        if (_suspended || !_enabled)
        {
            return false;
        }

        return Dispatch(_matcher.OnMouse(vk, down), _muteMatcher.OnMouse(vk, down), _unmuteMatcher.OnMouse(vk, down));
    }

    private bool Dispatch(MatchResult main, MatchResult mute, MatchResult unmute)
    {
        switch (main.Event)
        {
            case HotkeyEvent.Pressed:
                _ui.Post(_ => Pressed?.Invoke(), null);
                break;
            case HotkeyEvent.Released:
                _ui.Post(_ => Released?.Invoke(), null);
                break;
        }

        if (mute.Event == HotkeyEvent.Pressed)
        {
            _ui.Post(_ => MutePressed?.Invoke(), null);
        }

        if (unmute.Event == HotkeyEvent.Pressed)
        {
            _ui.Post(_ => UnmutePressed?.Invoke(), null);
        }

        if (main.SendDummyKey || mute.SendDummyKey || unmute.SendDummyKey)
        {
            // Not from inside the hook callback: SendInput there would re-enter the hook. Posted to the hook thread.
            _thread.Post(InputHook.SendDummyKey);
        }

        return main.Suppress || mute.Suppress || unmute.Suppress;
    }
}
