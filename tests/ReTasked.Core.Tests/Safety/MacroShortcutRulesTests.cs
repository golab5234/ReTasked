using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Safety;

public sealed class MacroShortcutRulesTests
{
    private static readonly HotkeySettings Keys = HotkeySettings.Default;

    [Theory]
    [InlineData(0x7B, HotkeyModifiers.None, HotkeyProblemKind.Duplicate)] // F12 = the emergency stop itself
    [InlineData(0x7B, HotkeyModifiers.Control, HotkeyProblemKind.StopKeyReused)]
    [InlineData(0x13, HotkeyModifiers.None, HotkeyProblemKind.PauseKey)]
    [InlineData(0x13, HotkeyModifiers.Control, HotkeyProblemKind.PauseKey)]
    [InlineData(0x78, HotkeyModifiers.None, HotkeyProblemKind.Duplicate)] // F9 = Play
    [InlineData(0x70, HotkeyModifiers.Control | HotkeyModifiers.Shift, HotkeyProblemKind.Duplicate)] // Open
    [InlineData('A', HotkeyModifiers.None, HotkeyProblemKind.TypingKey)]
    [InlineData('A', HotkeyModifiers.Shift, HotkeyProblemKind.TypingKey)]
    [InlineData('A', HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyProblemKind.CtrlAlt)] // AltGr+A on a Polish keyboard
    [InlineData('A', HotkeyModifiers.Win, HotkeyProblemKind.Win)]
    [InlineData(0x01, HotkeyModifiers.None, HotkeyProblemKind.Mouse)]
    [InlineData(0x1B, HotkeyModifiers.None, HotkeyProblemKind.ReservedKey)]
    [InlineData(0xE7, HotkeyModifiers.None, HotkeyProblemKind.UnknownKey)] // the key code of typed Unicode text
    public void M2_049_Forbidden_and_used_keys_are_refused_for_a_macro(int vk, HotkeyModifiers mods, HotkeyProblemKind expected) =>
        Assert.Equal(expected, HotkeyRules.MacroProblem(new Hotkey(vk, mods), Keys)?.Kind);

    [Fact]
    public void M2_049_A_free_key_is_accepted_and_a_program_shortcut_may_not_take_the_key_of_a_macro()
    {
        var f6 = new Hotkey(0x75);
        Assert.Null(HotkeyRules.MacroProblem(f6, Keys));
        Assert.Null(HotkeyRules.MacroConflict(Keys, [f6]));
        Assert.Equal(f6, HotkeyRules.MacroConflict(Keys.With(HotkeyCommand.Play, f6), [f6]));
        var ctrlF6 = new Hotkey(0x75, HotkeyModifiers.Control);
        Assert.Null(HotkeyRules.MacroConflict(Keys.With(HotkeyCommand.Play, f6), [ctrlF6]));
        Assert.Equal(ctrlF6, HotkeyRules.MacroConflict(Keys.With(HotkeyCommand.EmergencyStop, f6), [ctrlF6])); // the stop key is in no other shortcut
    }
}
