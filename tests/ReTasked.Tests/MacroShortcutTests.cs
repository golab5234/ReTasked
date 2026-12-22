using System.Diagnostics;
using System.IO;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using ReTasked.Input;
using ReTasked.Library;
using ReTasked.Platform.Input;
using ReTasked.Platform.Safety;
using Xunit;

namespace ReTasked.Tests;

public sealed class MacroShortcutTests : IDisposable
{
    private static readonly Hotkey F6 = new(0x75);
    private static readonly Hotkey CtrlF7 = new(0x76, HotkeyModifiers.Control);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "retasked-ms-" + Guid.NewGuid().ToString("N"));
    private readonly MacroLibrary _library;
    private readonly LibraryIndex _index;
    private readonly List<(string Key, string? Arg)> _messages = [];
    private readonly List<string> _played = [];
    private readonly List<bool> _asked = [];
    private bool _answer;
    private bool _idle = true;

    public MacroShortcutTests()
    {
        _library = new MacroLibrary(Path.Combine(_root, "macros"));
        _index = LibraryIndex.Load(Path.Combine(_root, "library.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string PathOf(string file) => Path.Combine(_library.Folder, file);

    private string Write(string file, string name = "m", int wheel = 120)
    {
        AtomicFile.WriteMacro(PathOf(file), new Macro { Name = name, Actions = { new WheelAction(0, wheel, false) } });
        return PathOf(file);
    }

    private MacroShortcuts Service() => new(_index, _library)
    {
        Apply = keys => [.. keys.Select(k => new MacroHotkeyRegistration(k, true, null))],
        Idle = () => _idle,
        Ask = (_, changed) =>
        {
            _asked.Add(changed);
            return _answer;
        },
        Play = (m, _) =>
        {
            _played.Add(m.Name);
            return true;
        },
        Message = (key, arg) => _messages.Add((key, arg)),
    };

    private static string Sha(string path)
    {
        AtomicFile.ReadMacro(path, out var sha);
        return sha;
    }

    [Fact]
    public async Task M2_051_A_foreign_macro_asks_once_and_the_consent_is_kept_for_that_content_only()
    {
        Write("farm.retask", "farm");
        var s = Service();
        s.Set("farm.retask", F6);
        await s.Pressed(F6, 0);
        Assert.Equal([false], _asked);
        Assert.Empty(_played); // refused in the preview

        _answer = true;
        await s.Pressed(F6, 0);
        await s.Pressed(F6, 0);
        Assert.Equal([false, false], _asked); // the third press plays at once
        Assert.Equal(["farm", "farm"], _played);

        _answer = false;
        Write("farm.retask", "farm", wheel: -120); // changed outside: the consent does not cover it
        await s.Pressed(F6, 0);
        Assert.Equal([false, false, true], _asked);
        Assert.Equal(2, _played.Count);
        Assert.True(LibraryIndex.Load(Path.Combine(_root, "library.json")).HasConsent("farm.retask"));
    }

    [Fact]
    public async Task M2_051_A_macro_recorded_and_saved_here_plays_at_once_and_an_untrusted_or_other_folder_save_does_not()
    {
        var path = Write("own.retask", "own");
        var s = Service();
        s.Set("own.retask", F6);
        s.Saved(path, Sha(path), trusted: false);
        s.Saved(Path.Combine(_root, "elsewhere", "own.retask"), Sha(path), trusted: true);
        await s.Pressed(F6, 0);
        Assert.Single(_asked);
        s.Saved(path, Sha(path), trusted: true);
        await s.Pressed(F6, 0);
        Assert.Single(_asked);
        Assert.Equal(["own"], _played);
    }

    [Fact]
    public async Task M2_051_A_file_replaced_right_after_the_save_is_not_approved()
    {
        var path = Write("own.retask", "own");
        var s = Service();
        s.Set("own.retask", F6);
        AtomicFile.WriteMacro(path, new Macro { Name = "own", Actions = { new WheelAction(0, 120, false) } }, out var written);
        Write("own.retask", "foreign", wheel: -120); // a sync tool puts another file there before the approval is stored
        s.Saved(path, written, trusted: true);
        _answer = false;
        await s.Pressed(F6, 0);
        Assert.Single(_asked);
        Assert.Empty(_played);
    }

    [Fact]
    public async Task M2_051_Missing_and_damaged_files_give_a_message_and_never_play()
    {
        Write("a.retask");
        var s = Service();
        s.Set("a.retask", F6);
        File.Move(PathOf("a.retask"), PathOf("moved.retask"));
        await s.Pressed(F6, 0);
        Assert.Equal(("Library.ShortcutMissing", F6 + " (a.retask)"), Assert.Single(_messages));
        Assert.Equal(["a.retask"], s.Missing);
        File.WriteAllText(PathOf("a.retask"), "not a macro");
        await s.Pressed(F6, 0);
        Assert.Equal("State.OpenFailed", _messages[^1].Key);
        Assert.Empty(_played);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task M2_051_Rename_keeps_the_shortcut_and_the_consent_and_delete_removes_them()
    {
        var path = Write("a.retask", "a");
        var s = Service();
        s.Saved(path, Sha(path), trusted: true);
        s.Set("a.retask", F6);
        var renamed = s.Rename(path, "\u017B\u00F3\u0142w");
        await s.Pressed(F6, 0);
        Assert.Equal(["\u017B\u00F3\u0142w"], _played);
        Assert.Empty(_asked);
        s.Delete(renamed);
        Assert.Empty(s.All);
        await s.Pressed(F6, 0);
        Assert.Single(_played);
    }

    [Fact]
    public async Task M2_050_A_second_press_while_the_first_is_handled_and_a_press_while_busy_do_nothing()
    {
        Write("a.retask", "a");
        MacroShortcuts? service = null;
        var nested = 0;
        service = new MacroShortcuts(_index, _library)
        {
            Idle = () => _idle,
            Ask = (_, _) =>
            {
                nested++;
                service!.Pressed(F6, 0).Wait(); // pressed again while the preview is open
                return true;
            },
            Play = (m, _) =>
            {
                _played.Add(m.Name);
                return true;
            },
        };
        service.Set("a.retask", F6);
        await service.Pressed(F6, 0);
        Assert.Equal(1, nested);
        Assert.Single(_played);
        _idle = false; // a recording started while the file was read
        await service.Pressed(F6, 0);
        Assert.Single(_played);
    }

    [Fact]
    public void M2_049_A_shortcut_that_collides_with_the_program_stays_off_and_is_reported()
    {
        Write("a.retask");
        Write("b.retask");
        _index.SetShortcut("a.retask", new Hotkey(Hotkey.VkF9)); // the program's Play key after the settings went back to the defaults
        _index.SetShortcut("b.retask", F6);
        IReadOnlyList<Hotkey> applied = [];
        var s = new MacroShortcuts(_index, _library)
        {
            Apply = keys =>
            {
                applied = keys;
                return [.. keys.Select(k => new MacroHotkeyRegistration(k, true, null))];
            },
        };
        Assert.Equal(["a.retask"], s.ApplyAll());
        Assert.Equal([F6], applied);
        Assert.Throws<ArgumentException>(() => s.Set("a.retask", F6)); // the key of another macro
    }

    [Fact]
    public void M2_050_Macro_keys_are_kept_out_of_recordings_and_act_only_when_idle()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { RecordMouseMode = MouseRecordMode.Desktop };
        session.ApplyMacroHotkeys([F6, CtrlF7]);
        Assert.Contains(0x75, session.Filter.OwnHotkeyVks);
        Assert.Contains(CtrlF7, session.Filter.OwnChords);
        Assert.DoesNotContain(0x76, session.Filter.OwnHotkeyVks); // the bare F7 is an ordinary key

        session.ApplyHotkeys(session.Hotkeys.With(HotkeyCommand.Play, new Hotkey(0x77))); // a program change keeps the macro keys filtered
        Assert.Contains(0x75, session.Filter.OwnHotkeyVks);
        Assert.Contains(CtrlF7, session.Filter.OwnChords);

        var pressed = new List<Hotkey>();
        session.MacroHotkeyPressed += (k, _) => pressed.Add(k);
        session.OnMacroHotkey(F6);
        session.SuspendHotkeys(true);
        session.OnMacroHotkey(F6);
        session.SuspendHotkeys(false);
        session.ToggleRecord();
        session.OnMacroHotkey(F6);
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 0x75, 0x40, down: true));
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 0x75, 0x40, down: false));
        session.Stop("test");
        Assert.Equal([F6], pressed);
        Assert.Empty(session.LastMacro!.Actions);
    }

    [Fact]
    public void M2_050_A_stop_pressed_while_the_file_loads_cancels_the_start_and_the_macro_in_memory_stays()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { SpeedPermille = 1000 };
        var mine = new Macro { Name = "unsaved", Actions = { new WheelAction(0, 0, false) } };
        session.SetMacro(mine, trusted: true);
        var macro = new Macro { Name = "library", Actions = { new WheelAction(0, 0, false), new WheelAction(300_000, 0, false) } };
        var ticket = session.StopTicket;
        session.Stop("Emergency stop key");
        Assert.False(session.PlayLibrary(macro, ticket));
        Assert.Equal(SessionMode.Idle, session.Mode);

        Assert.True(session.PlayLibrary(macro, session.StopTicket));
        Assert.False(session.PlayLibrary(macro, session.StopTicket)); // already playing
        Assert.Same(mine, session.LastMacro);
        session.Stop("test");
        Assert.True(SpinWait.SpinUntil(() => session.Mode == SessionMode.Idle, 5000));
    }
}
