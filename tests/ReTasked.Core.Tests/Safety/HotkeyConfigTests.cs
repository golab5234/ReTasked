using System.Text.Json.Nodes;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Safety;

public sealed class HotkeyConfigTests
{
    private const HotkeyModifiers Ctrl = HotkeyModifiers.Control;
    private const HotkeyModifiers Shift = HotkeyModifiers.Shift;
    private const HotkeyModifiers Alt = HotkeyModifiers.Alt;

    private static HotkeyProblemKind? Problem(HotkeyCommand command, Hotkey? key) =>
        HotkeyRules.Check(HotkeySettings.Default.With(command, key)).FirstOrDefault(p => p.Command == command)?.Kind;

    [Fact]
    public void M2_041_Defaults_pass_and_every_rejection_has_its_reason()
    {
        Assert.Empty(HotkeyRules.Check(HotkeySettings.Default));
        Assert.Equal(HotkeyProblemKind.Duplicate, Problem(HotkeyCommand.Play, new Hotkey(Hotkey.VkF10)));
        Assert.Equal(HotkeyProblemKind.Duplicate, Problem(HotkeyCommand.Record, new Hotkey(0x70, Ctrl | Shift))); // the Open bar command
        Assert.Equal(HotkeyProblemKind.PauseKey, Problem(HotkeyCommand.Record, new Hotkey(0x13, Ctrl)));
        Assert.Equal(HotkeyProblemKind.Win, Problem(HotkeyCommand.Record, new Hotkey(Hotkey.VkF10, HotkeyModifiers.Win)));
        Assert.Equal(HotkeyProblemKind.CtrlAlt, Problem(HotkeyCommand.Record, new Hotkey('R', Ctrl | Alt)));
        Assert.Equal(HotkeyProblemKind.CtrlAlt, Problem(HotkeyCommand.Open, new Hotkey(Hotkey.VkF10, Ctrl | Alt | Shift)));
        Assert.Equal(HotkeyProblemKind.TypingKey, Problem(HotkeyCommand.Record, new Hotkey('R')));
        Assert.Equal(HotkeyProblemKind.TypingKey, Problem(HotkeyCommand.Record, new Hotkey('7')));
        Assert.Equal(HotkeyProblemKind.TypingKey, Problem(HotkeyCommand.Record, new Hotkey(0x63)));
        Assert.Equal(HotkeyProblemKind.TypingKey, Problem(HotkeyCommand.Record, new Hotkey('R', Shift)));
        Assert.Equal(HotkeyProblemKind.TypingKey, Problem(HotkeyCommand.Record, new Hotkey(0xBC)));
        foreach (var vk in new[] { 0x20, 0x0D, 0x09, 0x1B })
        {
            Assert.Equal(HotkeyProblemKind.ReservedKey, Problem(HotkeyCommand.Record, new Hotkey(vk, Ctrl)));
        }

        foreach (var vk in new[] { 0x10, 0xA2, 0xA5, 0x5B })
        {
            Assert.Equal(HotkeyProblemKind.ModifierOnly, Problem(HotkeyCommand.Play, new Hotkey(vk)));
        }

        Assert.Equal(HotkeyProblemKind.Mouse, Problem(HotkeyCommand.Play, new Hotkey(Hotkey.VkLButton, Ctrl)));
        Assert.Equal(HotkeyProblemKind.StopWithModifiers, Problem(HotkeyCommand.EmergencyStop, new Hotkey(Hotkey.VkF11, Ctrl)));
        // The stop key fires whatever else is held, so its key is in no other shortcut, not even with modifiers.
        Assert.Equal(HotkeyProblemKind.StopKeyReused, Problem(HotkeyCommand.Save, new Hotkey(Hotkey.VkF12, Ctrl | Shift)));

        // Allowed: a letter with Ctrl, a chord whose key is a bare hotkey of another command, a disabled command.
        Assert.Null(Problem(HotkeyCommand.Record, new Hotkey('R', Ctrl)));
        Assert.Null(Problem(HotkeyCommand.Record, new Hotkey('R', Alt)));
        Assert.Null(Problem(HotkeyCommand.Play, null));
        Assert.Null(Problem(HotkeyCommand.EmergencyStop, null));
        Assert.Null(Problem(HotkeyCommand.Record, new Hotkey(Hotkey.VkF11)));
    }

    [Fact]
    public void M2_041_Warnings_for_F12_and_a_disabled_stop_key()
    {
        Assert.Contains(HotkeyWarning.F12Reserved, HotkeyRules.Warnings(HotkeySettings.Default));
        var moved = HotkeySettings.Default.With(HotkeyCommand.EmergencyStop, new Hotkey(Hotkey.VkF11));
        Assert.DoesNotContain(HotkeyWarning.F12Reserved, HotkeyRules.Warnings(moved));
        var off = HotkeySettings.Default.With(HotkeyCommand.EmergencyStop, null) with { CornerFailsafe = false };
        Assert.Contains(HotkeyWarning.StopDisabled, HotkeyRules.Warnings(off));
        Assert.True(off.EffectiveCornerFailsafe);
    }

    [Fact]
    public void M2_041_Key_names_are_readable_and_round_trip()
    {
        Assert.Equal("Ctrl+Shift+F10", HotkeyText.Format(new Hotkey(Hotkey.VkF10, Ctrl | Shift)));
        Assert.Equal("Alt+R", HotkeyText.Format(new Hotkey('R', Alt)));
        Assert.Equal("Ctrl+PageUp", HotkeyText.Format(new Hotkey(0x21, Ctrl)));
        Assert.Equal("Ctrl+Num5", HotkeyText.Format(new Hotkey(0x65, Ctrl)));
        for (var vk = 1; vk < 255; vk++)
        {
            foreach (var mods in new[] { HotkeyModifiers.None, Ctrl, Ctrl | Shift, Alt | Shift })
            {
                var key = new Hotkey(vk, mods);
                Assert.Equal(key, HotkeyText.Parse(HotkeyText.Format(key)));
            }
        }

        Assert.Null(HotkeyText.Parse("Ctrl+"));
        Assert.Null(HotkeyText.Parse("Hyper+F10"));
        Assert.Null(HotkeyText.Parse("0x1FF"));
        Assert.Null(HotkeyText.Parse(string.Empty));
    }

    [Fact]
    public void M2_042_Saved_hotkeys_survive_a_restart_and_old_files_get_the_defaults()
    {
        var custom = HotkeySettings.Default
            .With(HotkeyCommand.Play, new Hotkey('P', Ctrl))
            .With(HotkeyCommand.Speed, null)
            .With(HotkeyCommand.EmergencyStop, new Hotkey(Hotkey.VkF11));
        var json = JsonNode.Parse(HotkeyStore.ToJson(custom).ToJsonString())!.AsObject();
        var (loaded, repaired) = HotkeyStore.FromJson(json);
        Assert.False(repaired);
        Assert.Equal(new Hotkey('P', Ctrl), loaded.Play);
        Assert.Null(loaded.KeyOf(HotkeyCommand.Speed));
        Assert.Equal(new Hotkey(Hotkey.VkF11), loaded.EmergencyStop);
        Assert.Equal(new Hotkey(Hotkey.VkF10), loaded.Record);
        Assert.Equal(HotkeySettings.Default.KeyOf(HotkeyCommand.MoveBar), loaded.KeyOf(HotkeyCommand.MoveBar));

        var (old, oldRepaired) = HotkeyStore.FromJson(null);
        Assert.False(oldRepaired);
        Assert.Equal(new Hotkey(Hotkey.VkF10), old.Record);
        Assert.Equal(new Hotkey(Hotkey.VkF9), old.Play);
        Assert.Equal(new Hotkey(Hotkey.VkF12), old.EmergencyStop);
    }

    [Fact]
    public void M2_042_A_bad_entry_falls_back_without_touching_the_rest()
    {
        var json = new JsonObject { ["play"] = "Ctrl+P", ["record"] = "Nonsense+Q", ["open"] = 42, ["stop"] = null };
        var (loaded, repaired) = HotkeyStore.FromJson(json);
        Assert.True(repaired);
        Assert.Equal(new Hotkey('P', Ctrl), loaded.Play);
        Assert.Equal(new Hotkey(Hotkey.VkF10), loaded.Record);
        Assert.Equal(HotkeySettings.Default.KeyOf(HotkeyCommand.Open), loaded.KeyOf(HotkeyCommand.Open));
        Assert.Null(loaded.EmergencyStop);

        // A set that breaks the rules (here a duplicate) is replaced by the defaults as a whole.
        var (dup, dupRepaired) = HotkeyStore.FromJson(new JsonObject { ["play"] = "F10" });
        Assert.True(dupRepaired);
        Assert.Equal(HotkeySettings.Default.Play, dup.Play);
        Assert.Empty(HotkeyRules.Check(dup));
    }

    [Fact]
    public void M2_043_Bare_keys_are_filtered_by_key_and_chords_only_as_chords()
    {
        var s = HotkeySettings.Default.With(HotkeyCommand.Record, new Hotkey('R', Ctrl));
        Assert.DoesNotContain('R', s.Vks);
        Assert.Contains(new Hotkey('R', Ctrl), s.Chords);
        Assert.Contains(Hotkey.VkF12, s.Vks);
        Assert.Contains(Hotkey.VkF9, s.Vks);
        Assert.DoesNotContain(Hotkey.VkF10, s.Vks); // F10 is no longer a hotkey; only Ctrl+Shift+F10 (move bar) is
    }

    [Theory]
    [InlineData(0x07)]
    [InlineData(0x3A)]
    [InlineData(0x88)]
    [InlineData(0xC3)]
    [InlineData(0xE5)]
    [InlineData(0xE7)]
    [InlineData(0xFC)]
    public void M2_041_Key_codes_that_are_no_real_key_are_refused_also_from_a_hand_edited_file(int vk)
    {
        Assert.Equal(HotkeyProblemKind.UnknownKey, HotkeyRules.KeyProblem(HotkeyCommand.EmergencyStop, new Hotkey(vk)));
        Assert.Equal(HotkeyProblemKind.UnknownKey, HotkeyRules.KeyProblem(HotkeyCommand.Play, new Hotkey(vk, Ctrl)));
        var o = HotkeyStore.ToJson(HotkeySettings.Default);
        o["stop"] = "0x" + vk.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
        var (read, repaired) = HotkeyStore.FromJson(o);
        Assert.True(repaired);
        Assert.Equal(HotkeySettings.Default.EmergencyStop, read.EmergencyStop); // never a stop key that cannot be pressed
        Assert.Null(HotkeyRules.KeyProblem(HotkeyCommand.Play, new Hotkey(0xE6, Ctrl))); // OEM keys stay allowed
    }
}
