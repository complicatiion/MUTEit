using MUTEit.Core.Audio;
using MUTEit.Core.Diagnostics;
using MUTEit.Core.Input;
using MUTEit.Core.Localization;
using MUTEit.Core.Settings;
using MUTEit.Core.Theme;

namespace MUTEit.Core.Tests;

public class HotkeyMatcherTests
{
    private static HotkeyMatcher Matcher(HotkeyBinding binding, bool ignore = false, bool suppress = false)
    {
        var matcher = new HotkeyMatcher();
        matcher.Configure(binding, ignore, suppress);
        return matcher;
    }

    [Fact]
    public void Exact_combination_fires_once_despite_auto_repeat()
    {
        var m = Matcher(new HotkeyBinding(Vk.M, HotkeyModifiers.Control | HotkeyModifiers.Shift));
        m.OnKey(Vk.LControl, true);
        m.OnKey(Vk.LShift, true);
        Assert.Equal(HotkeyEvent.Pressed, m.OnKey(Vk.M, true).Event);
        Assert.Equal(HotkeyEvent.None, m.OnKey(Vk.M, true).Event);
        Assert.Equal(HotkeyEvent.None, m.OnKey(Vk.M, true).Event);
        Assert.Equal(HotkeyEvent.Released, m.OnKey(Vk.M, false).Event);
    }

    [Fact]
    public void Extra_modifier_blocks_unless_ignored()
    {
        var strict = Matcher(new HotkeyBinding(0x70)); // F1
        strict.OnKey(Vk.LShift, true);
        Assert.Equal(HotkeyEvent.None, strict.OnKey(0x70, true).Event);

        var relaxed = Matcher(new HotkeyBinding(0x70), ignore: true);
        relaxed.OnKey(Vk.LShift, true);
        Assert.Equal(HotkeyEvent.Pressed, relaxed.OnKey(0x70, true).Event);
    }

    [Fact]
    public void Ignore_modifiers_still_requires_the_configured_ones()
    {
        var m = Matcher(new HotkeyBinding(Vk.M, HotkeyModifiers.Control), ignore: true);
        Assert.Equal(HotkeyEvent.None, m.OnKey(Vk.M, true).Event);
        m.OnKey(Vk.M, false);
        m.OnKey(Vk.RControl, true);
        m.OnKey(Vk.LShift, true);
        Assert.Equal(HotkeyEvent.Pressed, m.OnKey(Vk.M, true).Event);
    }

    [Fact]
    public void Suppress_swallows_down_repeat_and_up_together()
    {
        var m = Matcher(new HotkeyBinding(0x70), suppress: true);
        Assert.True(m.OnKey(0x70, true).Suppress);
        Assert.True(m.OnKey(0x70, true).Suppress);
        Assert.True(m.OnKey(0x70, false).Suppress);

        // Other keys are never swallowed.
        Assert.False(m.OnKey(0x71, true).Suppress);
    }

    [Fact]
    public void Release_is_reported_even_when_modifiers_were_let_go_first()
    {
        var m = Matcher(new HotkeyBinding(Vk.M, HotkeyModifiers.Control), suppress: true);
        m.OnKey(Vk.LControl, true);
        Assert.Equal(HotkeyEvent.Pressed, m.OnKey(Vk.M, true).Event);
        m.OnKey(Vk.LControl, false);
        var up = m.OnKey(Vk.M, false);
        Assert.Equal(HotkeyEvent.Released, up.Event);
        Assert.True(up.Suppress);
    }

    [Fact]
    public void Modifier_alone_works_as_push_to_talk_key()
    {
        var m = Matcher(new HotkeyBinding(Vk.RControl));
        Assert.Equal(HotkeyEvent.Pressed, m.OnKey(Vk.RControl, true).Event);
        Assert.True(m.IsActive);
        Assert.Equal(HotkeyEvent.Released, m.OnKey(Vk.RControl, false).Event);

        // Left Ctrl is a different key.
        Assert.Equal(HotkeyEvent.None, m.OnKey(Vk.LControl, true).Event);
    }

    [Fact]
    public void Win_or_alt_combination_asks_for_dummy_key_when_suppressed()
    {
        var m = Matcher(new HotkeyBinding(Vk.M, HotkeyModifiers.Win), suppress: true);
        m.OnKey(Vk.LWin, true);
        Assert.True(m.OnKey(Vk.M, true).SendDummyKey);

        var plain = Matcher(new HotkeyBinding(Vk.M, HotkeyModifiers.Control), suppress: true);
        plain.OnKey(Vk.LControl, true);
        Assert.False(plain.OnKey(Vk.M, true).SendDummyKey);
    }

    [Fact]
    public void Mouse_buttons_only_when_bound()
    {
        var mouse = Matcher(new HotkeyBinding(Vk.XButton1));
        Assert.Equal(HotkeyEvent.Pressed, mouse.OnMouse(Vk.XButton1, true).Event);
        Assert.Equal(HotkeyEvent.Released, mouse.OnMouse(Vk.XButton1, false).Event);
        Assert.Equal(HotkeyEvent.None, mouse.OnMouse(Vk.XButton2, true).Event);

        var keyboard = Matcher(HotkeyBinding.Default);
        Assert.Equal(HotkeyEvent.None, keyboard.OnMouse(Vk.XButton1, true).Event);
    }

    [Fact]
    public void Reset_reports_a_cut_off_press()
    {
        var m = Matcher(new HotkeyBinding(0x70));
        m.OnKey(0x70, true);
        Assert.True(m.Reset());
        Assert.False(m.IsActive);
        Assert.False(m.Reset());
    }
}

public class HotkeyRecorderTests
{
    [Fact]
    public void Records_modifiers_and_key()
    {
        var r = new HotkeyRecorder();
        Assert.Equal(RecorderOutcome.Continue, r.OnKey(Vk.LControl, true, 0));
        Assert.Equal(RecorderOutcome.Continue, r.OnKey(Vk.RMenu, true, 5));
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, r.HeldModifiers);
        Assert.Equal(RecorderOutcome.Assigned, r.OnKey(Vk.M, true, 10));
        Assert.Equal(new HotkeyBinding(Vk.M, HotkeyModifiers.Control | HotkeyModifiers.Alt), r.Result);
    }

    [Fact]
    public void Single_modifier_press_and_release_is_the_hotkey()
    {
        var r = new HotkeyRecorder();
        r.OnKey(Vk.RControl, true, 0);
        Assert.Equal(RecorderOutcome.Assigned, r.OnKey(Vk.RControl, false, 100));
        Assert.Equal(new HotkeyBinding(Vk.RControl), r.Result);
    }

    [Fact]
    public void Escape_once_clears_after_the_double_press_time()
    {
        var r = new HotkeyRecorder();
        Assert.Equal(RecorderOutcome.Continue, r.OnKey(Vk.Escape, true, 1000));
        Assert.True(r.HasPendingClear);
        Assert.Equal(RecorderOutcome.Continue, r.OnTimer(1000 + HotkeyRecorder.DoublePressMs));
        Assert.Equal(RecorderOutcome.Cleared, r.OnTimer(1001 + HotkeyRecorder.DoublePressMs));
        Assert.Null(r.Result);
    }

    [Fact]
    public void Escape_twice_assigns_escape()
    {
        var r = new HotkeyRecorder();
        r.OnKey(Vk.Back, true, 1000);
        r.OnKey(Vk.Back, false, 1050);
        Assert.Equal(RecorderOutcome.Assigned, r.OnKey(Vk.Back, true, 1200));
        Assert.Equal(new HotkeyBinding(Vk.Back), r.Result);
    }

    [Fact]
    public void Delete_with_modifier_is_a_normal_hotkey()
    {
        var r = new HotkeyRecorder();
        r.OnKey(Vk.LShift, true, 0);
        Assert.Equal(RecorderOutcome.Assigned, r.OnKey(Vk.Delete, true, 10));
        Assert.Equal(new HotkeyBinding(Vk.Delete, HotkeyModifiers.Shift), r.Result);
    }

    [Fact]
    public void Mouse_side_button_with_modifier()
    {
        var r = new HotkeyRecorder();
        r.OnKey(Vk.LControl, true, 0);
        Assert.Equal(RecorderOutcome.Continue, r.OnMouse(Vk.LButton, true, 5));
        Assert.Equal(RecorderOutcome.Assigned, r.OnMouse(Vk.XButton2, true, 10));
        Assert.Equal(new HotkeyBinding(Vk.XButton2, HotkeyModifiers.Control), r.Result);
    }
}

public class HotkeyBindingTests
{
    [Fact]
    public void Main_key_modifier_is_not_a_required_modifier()
    {
        var binding = new HotkeyBinding(Vk.RControl, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        Assert.Equal(HotkeyModifiers.Shift, binding.Modifiers);
    }

    [Fact]
    public void Left_and_right_mouse_buttons_are_invalid()
    {
        Assert.False(new HotkeyBinding(Vk.LButton).IsValid);
        Assert.False(new HotkeyBinding(Vk.RButton, HotkeyModifiers.Control).IsValid);
        Assert.True(new HotkeyBinding(Vk.MButton).IsValid);
    }

    [Fact]
    public void Display_is_localised()
    {
        Loc.SetLanguage("de");
        try
        {
            Assert.Equal("Strg + Alt + Umschalt + M", HotkeyBinding.Default.Display());
            Assert.Equal("Strg rechts", new HotkeyBinding(Vk.RControl).Display());
            Assert.Equal("Strg + Maustaste 4 (zurück)", new HotkeyBinding(Vk.XButton1, HotkeyModifiers.Control).Display());
        }
        finally
        {
            Loc.SetLanguage("en");
        }

        Assert.Equal("Ctrl + F12", new HotkeyBinding(0x7B, HotkeyModifiers.Control).Display());
        Assert.Equal("Ctrl + Shift + …", HotkeyBinding.DisplayPartial(HotkeyModifiers.Control | HotkeyModifiers.Shift));
    }
}

public class MuteLogicTests
{
    [Theory]
    [InlineData(MuteMode.Toggle, MuteAction.Toggle, MuteAction.None)]
    [InlineData(MuteMode.PushToTalk, MuteAction.Unmute, MuteAction.Mute)]
    [InlineData(MuteMode.PushToMute, MuteAction.Mute, MuteAction.Unmute)]
    public void Hotkey_press_and_release(MuteMode mode, MuteAction pressed, MuteAction released)
    {
        Assert.Equal(pressed, MuteLogic.OnHotkeyPressed(mode));
        Assert.Equal(released, MuteLogic.OnHotkeyReleased(mode));
    }

    [Fact]
    public void Push_modes_win_over_the_initial_state()
    {
        Assert.Equal(MuteAction.Mute, MuteLogic.OnStartup(InitialMicState.Unmute, MuteMode.PushToTalk));
        Assert.Equal(MuteAction.Unmute, MuteLogic.OnStartup(InitialMicState.Mute, MuteMode.PushToMute));
        Assert.Equal(MuteAction.None, MuteLogic.OnStartup(InitialMicState.DoNotChange, MuteMode.Toggle));
        Assert.Equal(MuteAction.Mute, MuteLogic.OnStartup(InitialMicState.Mute, MuteMode.Toggle));
    }

    [Fact]
    public void Toggle_on_mixed_state_mutes_everything()
    {
        Assert.True(MuteLogic.Target(MuteAction.Toggle, MicState.Mixed));
        Assert.True(MuteLogic.Target(MuteAction.Toggle, MicState.Unmuted));
        Assert.False(MuteLogic.Target(MuteAction.Toggle, MicState.Muted));
        Assert.Null(MuteLogic.Target(MuteAction.Toggle, MicState.Unavailable));
        Assert.Null(MuteLogic.Target(MuteAction.None, MicState.Muted));
    }

    [Fact]
    public void No_sound_on_every_push_press_unless_enabled()
    {
        var s = new MuteitSettings { Mode = MuteMode.PushToTalk };
        Assert.False(MuteLogic.ShouldPlaySound(s, false, MuteSource.Hotkey));
        Assert.True(MuteLogic.ShouldPlaySound(s, false, MuteSource.Tray));
        s.SoundInPushModes = true;
        Assert.True(MuteLogic.ShouldPlaySound(s, false, MuteSource.Hotkey));
        Assert.False(MuteLogic.ShouldPlaySound(s, true, MuteSource.Startup));
        s.SoundOnMute = false;
        Assert.False(MuteLogic.ShouldPlaySound(s, true, MuteSource.Tray));
    }

    [Fact]
    public void Overlay_is_off_by_default_and_follows_the_visibility()
    {
        var s = new MuteitSettings();
        Assert.False(MuteLogic.OverlayVisible(s, MicState.Muted));
        s.OverlayEnabled = true;
        Assert.True(MuteLogic.OverlayVisible(s, MicState.Unmuted));
        s.OverlayVisibility = OverlayVisibility.WhenMuted;
        Assert.True(MuteLogic.OverlayVisible(s, MicState.Muted));
        Assert.True(MuteLogic.OverlayVisible(s, MicState.Mixed));
        Assert.False(MuteLogic.OverlayVisible(s, MicState.Unmuted));
        s.OverlayVisibility = OverlayVisibility.WhenUnmuted;
        Assert.True(MuteLogic.OverlayVisible(s, MicState.Unmuted));
        s.OverlayVisibility = OverlayVisibility.Always;
        Assert.True(MuteLogic.OverlayVisible(s, MicState.Unavailable));
    }
}

public class LockAndExitTests
{
    [Fact]
    public void Keep_unmutes_on_exit_only_in_push_to_talk()
    {
        Assert.Equal(MuteAction.None, MuteLogic.OnExit(ExitMicState.Keep, MuteMode.Toggle));
        Assert.Equal(MuteAction.None, MuteLogic.OnExit(ExitMicState.Keep, MuteMode.PushToMute));
        Assert.Equal(MuteAction.Unmute, MuteLogic.OnExit(ExitMicState.Keep, MuteMode.PushToTalk));
        Assert.Equal(MuteAction.Mute, MuteLogic.OnExit(ExitMicState.Mute, MuteMode.PushToTalk));
    }

    [Fact]
    public void Lock_mutes_only_when_switched_on_and_never_plays_a_sound()
    {
        var s = new MuteitSettings { SoundOnMute = true };
        Assert.Equal(MuteAction.None, MuteLogic.OnLock(s));
        s.MuteOnLock = true;
        Assert.Equal(MuteAction.Mute, MuteLogic.OnLock(s));
        Assert.False(MuteLogic.ShouldPlaySound(s, true, MuteSource.Lock));
    }
}

public class ThemeMigrationTests
{
    [Fact]
    public void Version_3_dark_becomes_mica_dark_other_themes_stay()
    {
        Assert.Equal(ThemeMode.MicaDark, SettingsStore.Parse("{\"Version\":3,\"Theme\":\"Dark\"}").Theme);
        Assert.Equal(ThemeMode.Light, SettingsStore.Parse("{\"Version\":3,\"Theme\":\"Light\"}").Theme);
        Assert.Equal(ThemeMode.System, SettingsStore.Parse("{\"Version\":3,\"Theme\":\"System\"}").Theme);

        // A Dark chosen in 0.0.4 or later is kept.
        Assert.Equal(ThemeMode.Dark, SettingsStore.Parse("{\"Version\":4,\"Theme\":\"Dark\"}").Theme);
    }

    [Fact]
    public void Transparency_is_off_by_default_existing_choice_is_kept()
    {
        Assert.False(new MuteitSettings().Normalize().Transparency);
        Assert.True(SettingsStore.Parse("{\"Version\":4,\"Transparency\":true}").Transparency);
        Assert.False(SettingsStore.Parse("{\"Version\":4,\"Transparency\":false,\"UseWindowsAccent\":false}").Transparency);
        Assert.False(SettingsStore.Parse("{\"Version\":4,\"Transparency\":false,\"UseWindowsAccent\":false}").UseWindowsAccent);
        var migrated = SettingsStore.Parse("{\"Version\":3,\"Theme\":\"Dark\",\"Transparency\":true}");
        Assert.True(migrated.Transparency);
        Assert.Equal(ThemeMode.MicaDark, migrated.Theme);
    }

    [Fact]
    public void Mica_themes_are_recognised()
    {
        Assert.True(ThemeMode.MicaDark.IsMica());
        Assert.True(ThemeMode.MicaLight.IsMica());
        Assert.False(ThemeMode.Dark.IsMica());
        Assert.False(ThemeMode.System.IsMica());
    }
}

public class StoreRobustnessTests
{
    [Fact]
    public void Damaged_file_falls_back_to_the_last_good_copy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muteit-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(dir);
            store.Update(s => s.Mode = MuteMode.PushToTalk);
            store.Update(s => s.OverlayEnabled = true);   // .bak = state with PushToTalk
            File.WriteAllText(store.FilePath, string.Empty); // e.g. power cut

            var loaded = store.Load();
            Assert.Equal(MuteMode.PushToTalk, loaded.Mode);
            Assert.True(File.Exists(store.FilePath + ".damaged"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void Damaged_file_without_backup_gives_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muteit-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var store = new SettingsStore(dir);
            File.WriteAllText(store.FilePath, "{ not json");
            Assert.Equal(MuteMode.Toggle, store.Load().Mode);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}

public class AppLogTests
{
    [Fact]
    public void Info_only_with_the_switch_fatal_always()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muteit-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppLog.Configure(dir, enabled: false);
            AppLog.Info("hidden");
            AppLog.Fatal("crash", new InvalidOperationException("boom"));
            var text = File.ReadAllText(Path.Combine(dir, AppLog.FileName));
            Assert.DoesNotContain("hidden", text, StringComparison.Ordinal);
            Assert.Contains("boom", text, StringComparison.Ordinal);

            AppLog.Configure(dir, enabled: true);
            AppLog.Info("visible");
            Assert.Contains("visible", File.ReadAllText(Path.Combine(dir, AppLog.FileName)), StringComparison.Ordinal);
        }
        finally
        {
            AppLog.Configure(Path.GetTempPath(), enabled: false);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void Log_rotates_above_one_megabyte()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muteit-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, AppLog.FileName), new string('x', 1024 * 1024 + 10));
            AppLog.Configure(dir, enabled: true);
            AppLog.Info("after rotation");
            Assert.True(File.Exists(Path.Combine(dir, "muteit.1.log")));
            Assert.True(new FileInfo(Path.Combine(dir, AppLog.FileName)).Length < 1024);
        }
        finally
        {
            AppLog.Configure(Path.GetTempPath(), enabled: false);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}

public class InstallerDefaultsTests
{
    [Fact]
    public void Check_boxes_are_parsed_and_applied()
    {
        var values = InstallerDefaults.Parse(["--setup-defaults", "autostart=0", "overlay=1", "taskbar=0", "transparency=0", "accent=1", "unknown=1"]);
        Assert.Equal(5, values.Count);

        var s = new MuteitSettings();
        InstallerDefaults.Apply(s, values);
        Assert.False(s.AutostartDefault);
        Assert.True(s.OverlayEnabled);
        Assert.False(s.TaskbarButton);
        Assert.False(s.Transparency);
        Assert.True(s.UseWindowsAccent);
    }
}

public class MachineDefaultsTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "muteit-md-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Start_values_and_locks_are_read()
    {
        var d = MachineDefaults.Parse("""{ "Settings": { "Mode": "PushToTalk", "OverlayEnabled": true }, "Locked": [ "mode", "Version", "Nope" ] }""");
        Assert.Equal(MuteMode.PushToTalk, d.Start.Mode);
        Assert.True(d.Start.OverlayEnabled);
        Assert.True(d.IsLocked("Mode"));
        Assert.False(d.IsLocked("Version"));
        Assert.Single(d.Locked);
    }

    [Fact]
    public void New_user_gets_start_values_locked_values_always_win()
    {
        var dir = TempDir();
        try
        {
            var d = MachineDefaults.Parse("""{ "Settings": { "Mode": "PushToTalk", "Transparency": false }, "Locked": [ "Mode" ] }""");
            var store = new SettingsStore(dir, d);
            var first = store.Load();
            Assert.Equal(MuteMode.PushToTalk, first.Mode);
            Assert.False(first.Transparency);

            // Unlocked setting can be changed, locked one is put back.
            var changed = store.Update(s =>
            {
                s.Transparency = true;
                s.Mode = MuteMode.Toggle;
            });
            Assert.True(changed.Transparency);
            Assert.Equal(MuteMode.PushToTalk, changed.Mode);
            Assert.Equal(MuteMode.PushToTalk, store.Reset().Mode);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void Defaults_file_is_written_only_once()
    {
        var dir = TempDir();
        try
        {
            Assert.True(MachineDefaults.WriteIfMissing(dir, j => InstallerDefaults.Fill(j, InstallerDefaults.Parse(["overlay=1"]))));
            Assert.False(MachineDefaults.WriteIfMissing(dir, j => InstallerDefaults.Fill(j, InstallerDefaults.Parse(["overlay=0"]))));
            Assert.True(MachineDefaults.Load(dir).Start.OverlayEnabled);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void Broken_defaults_file_is_ignored()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, MachineDefaults.FileName), "{ broken");
            Assert.Empty(MachineDefaults.Load(dir).Locked);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}

public class ExtraHotkeyTests
{
    [Fact]
    public void Extra_hotkeys_are_saved_and_invalid_ones_dropped()
    {
        var s = SettingsStore.Parse("{\"MuteHotkey\":{\"Key\":119,\"Modifiers\":\"Control\"},\"UnmuteHotkey\":{\"Key\":1}}");
        Assert.NotNull(s.MuteHotkey);
        Assert.Null(s.UnmuteHotkey); // left mouse button is not allowed
    }
}

public class AccentRulesTests
{
    [Theory]
    [InlineData("#E81123", true)] // Windows red
    [InlineData("#C30052", true)] // Windows raspberry
    [InlineData("#FF8C00", false)] // dark orange: hue 33°, just outside the red window
    [InlineData("#0078D4", false)] // Windows blue
    [InlineData("#4FD1C5", false)]
    [InlineData("#767676", false)] // grey
    public void Red_like_accents_are_detected(string hex, bool redLike)
    {
        Assert.Equal(redLike, AccentRules.IsRedLike(Rgb.FromHex(hex)));
    }

    [Fact]
    public void Default_is_teal_and_red_windows_accent_falls_back()
    {
        var teal = AccentRules.Resolve(null, useWindowsAccent: false, dark: true);
        Assert.Equal("#4FD1C5", teal.Accent.Hex);
        Assert.False(teal.FellBack);

        var red = AccentRules.Resolve(Rgb.FromHex("#E81123"), useWindowsAccent: true, dark: true);
        Assert.Equal("#4FD1C5", red.Accent.Hex);
        Assert.True(red.FellBack);

        Assert.Equal("#0F766E", AccentRules.Resolve(null, false, dark: false).Accent.Hex);
    }

    [Fact]
    public void Windows_accent_reaches_aa_contrast()
    {
        var dark = AccentRules.Resolve(Rgb.FromHex("#0063B1"), useWindowsAccent: true, dark: true);
        Assert.True(Rgb.Contrast(dark.Accent, AccentRules.DarkBackground) >= 4.5);

        var light = AccentRules.Resolve(Rgb.FromHex("#60CDFF"), useWindowsAccent: true, dark: false);
        Assert.True(Rgb.Contrast(light.Accent, AccentRules.LightBackground) >= 4.5);
    }

    [Fact]
    public void Text_on_accent_is_readable()
    {
        foreach (var dark in new[] { true, false })
        {
            var set = AccentRules.Resolve(null, false, dark);
            Assert.True(Rgb.Contrast(set.Accent, set.OnAccent) >= 4.5);
        }
    }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_match_the_specification()
    {
        var s = new MuteitSettings().Normalize();
        Assert.Equal(DeviceSelection.DefaultCommunications, s.Microphone);
        Assert.Equal(MuteMode.Toggle, s.Mode);
        Assert.Equal(HotkeyBinding.Default, s.Hotkey);
        Assert.False(s.OverlayEnabled);
        Assert.False(s.TaskbarButton);
        Assert.False(s.Transparency);
        Assert.True(s.UseWindowsAccent);
        Assert.True(s.AutostartDefault);
        Assert.False(s.StatusAccent);
        Assert.False(s.LockLevel);
        Assert.False(s.SpeakingHint);
        Assert.False(s.OverlayHideFullscreen);
        Assert.Null(s.MuteHotkey);
        Assert.Null(s.UnmuteHotkey);
        Assert.Equal(ThemeMode.MicaDark, s.Theme);
        Assert.False(s.MuteOnLock);
        Assert.False(s.LogEnabled);
        Assert.False(s.UpdateCheckEnabled);
        Assert.False(s.Notifications);
        Assert.Equal(OverlayVisibility.Always, s.OverlayVisibility);
        Assert.Equal(OverlayStyle.Microphone, s.OverlayStyle);
        Assert.Equal(OverlayAnchor.BottomRight, s.OverlayAnchor);
        Assert.Null(s.OverlayScreen);
    }

    [Fact]
    public void Version_2_files_get_a_corner_or_keep_the_free_position()
    {
        var corner = SettingsStore.Parse("{\"Version\":2,\"OverlayEnabled\":true}");
        Assert.Equal(OverlayAnchor.BottomRight, corner.OverlayAnchor);
        Assert.Equal(OverlayStyle.Microphone, corner.OverlayStyle);

        var free = SettingsStore.Parse("{\"Version\":2,\"OverlayX\":40,\"OverlayY\":60}");
        Assert.Equal(OverlayAnchor.Free, free.OverlayAnchor);
        Assert.Equal(40, free.OverlayX);
        Assert.Equal(MuteitSettings.CurrentVersion, free.Version);
    }

    [Fact]
    public void Free_anchor_without_position_falls_back_to_a_corner()
    {
        var s = new MuteitSettings { OverlayAnchor = OverlayAnchor.Free, OverlayScreen = "  ", OverlayStyle = (OverlayStyle)9 }.Normalize();
        Assert.Equal(OverlayAnchor.BottomRight, s.OverlayAnchor);
        Assert.Null(s.OverlayScreen);
        Assert.Equal(OverlayStyle.Microphone, s.OverlayStyle);
    }

    [Fact]
    public void Json_round_trip_keeps_hotkey_and_enums()
    {
        var s = new MuteitSettings
        {
            Hotkey = new HotkeyBinding(Vk.XButton2, HotkeyModifiers.Control | HotkeyModifiers.Win),
            Mode = MuteMode.PushToTalk,
            OverlayEnabled = true,
            OverlayVisibility = OverlayVisibility.Always,
            Theme = ThemeMode.Light,
        };

        var json = SettingsStore.Serialize(s);
        Assert.Contains("\"PushToTalk\"", json, StringComparison.Ordinal);
        var back = SettingsStore.Parse(json);
        Assert.Equal(s.Hotkey, back.Hotkey);
        Assert.Equal(MuteMode.PushToTalk, back.Mode);
        Assert.Equal(OverlayVisibility.Always, back.OverlayVisibility);
        Assert.Equal(ThemeMode.Light, back.Theme);
    }

    [Fact]
    public void Normalize_repairs_values()
    {
        var s = new MuteitSettings
        {
            SoundVolume = 300,
            OverlaySize = 4,
            OverlayOpacity = 0,
            OverlayX = 10,
            OverlayY = null,
            IconMode = IconMode.Dedicated,
            MutedIconPath = "  ",
            OutputDevice = DeviceSelection.All,
            Language = "fr",
            Hotkey = new HotkeyBinding(Vk.LButton),
        }.Normalize();

        Assert.Equal(100, s.SoundVolume);
        Assert.Equal(MuteitSettings.MinOverlaySize, s.OverlaySize);
        Assert.Equal(MuteitSettings.MinOverlayOpacity, s.OverlayOpacity);
        Assert.Null(s.OverlayX);
        Assert.Equal(IconMode.Default, s.IconMode);
        Assert.Equal(DeviceSelection.DefaultOutput, s.OutputDevice);
        Assert.Equal("auto", s.Language);
        Assert.Null(s.Hotkey);
    }

    [Fact]
    public void Store_update_is_read_modify_write()
    {
        var dir = Path.Combine(Path.GetTempPath(), "muteit-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(dir);
            store.Update(s => s.Mode = MuteMode.PushToMute);
            store.Update(s => s.OverlayEnabled = true);
            var loaded = store.Load();
            Assert.Equal(MuteMode.PushToMute, loaded.Mode);
            Assert.True(loaded.OverlayEnabled);

            var exported = SettingsStore.Export(store.Update(s => s.OverlayX = s.OverlayY = 100));
            Assert.Null(SettingsStore.Parse(exported).OverlayX);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Every_string_has_both_languages()
    {
        foreach (var (key, (en, de)) in Strings.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.False(string.IsNullOrWhiteSpace(de), key);
        }
    }
}

/// <summary>XAML resource dictionaries: a key twice in the same dictionary stops the settings window at start.</summary>
public class XamlResourceTests
{
    [Fact]
    public void No_duplicate_keys_in_one_dictionary()
    {
        // Repository root: above the test output (or MUTEIT_REPO when the tests run from a copy).
        var dir = new DirectoryInfo(Environment.GetEnvironmentVariable("MUTEIT_REPO") ?? AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MUTEit.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var xaml = System.Xml.Linq.XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var files = Directory.GetFiles(Path.Combine(dir!.FullName, "src"), "*.axaml", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var duplicates = new List<string>();
        foreach (var file in files)
        {
            var doc = System.Xml.Linq.XDocument.Load(file);
            foreach (var parent in doc.Descendants())
            {
                duplicates.AddRange(parent.Elements()
                    .Select(e => (string?)e.Attribute(xaml + "Key"))
                    .Where(k => k is not null)
                    .GroupBy(k => k)
                    .Where(g => g.Count() > 1)
                    .Select(g => $"{Path.GetFileName(file)}: {g.Key}"));
            }
        }

        Assert.Empty(duplicates);
    }
}
