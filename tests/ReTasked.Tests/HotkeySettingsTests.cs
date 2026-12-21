using System.IO;
using ReTasked.Core.Safety;
using ReTasked.Storage;
using Xunit;

namespace ReTasked.Tests;

public sealed class HotkeySettingsTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "retasked-hk-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void M2_042_Changed_hotkeys_are_saved_and_read_back_after_a_restart()
    {
        var path = TempPath();
        try
        {
            var s = AppSettings.Load(path);
            s.Hotkeys = s.Hotkeys.With(HotkeyCommand.Play, new Hotkey('P', HotkeyModifiers.Control));
            s.Save(path);
            var again = AppSettings.Load(path);
            Assert.Equal(new Hotkey('P', HotkeyModifiers.Control), again.Hotkeys.Play);
            Assert.Equal(new Hotkey(Hotkey.VkF10), again.Hotkeys.Record);
            Assert.Contains("\"play\": \"Ctrl+P\"", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void M2_042_An_old_file_gets_F10_F9_F12_and_a_bad_hotkeys_entry_keeps_the_other_settings()
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(path, """{"schemaVersion":2,"loops":5,"theme":"light"}""");
            var old = AppSettings.Load(path);
            Assert.Equal(HotkeySettings.Default.Record, old.Hotkeys.Record);
            Assert.Equal(HotkeySettings.Default.Play, old.Hotkeys.Play);
            Assert.Equal(HotkeySettings.Default.EmergencyStop, old.Hotkeys.EmergencyStop);
            Assert.False(old.HotkeysRepaired);

            File.WriteAllText(path, """{"schemaVersion":2,"loops":5,"theme":"light","hotkeys":"garbage"}""");
            var bad = AppSettings.Load(path);
            Assert.False(bad.RecoveredFromCorruption);
            Assert.True(bad.HotkeysRepaired);
            Assert.Equal(5, bad.Loops);
            Assert.Equal("light", bad.Theme);
            Assert.Equal(HotkeySettings.Default.Play, bad.Hotkeys.Play);

            File.WriteAllText(path, """{"schemaVersion":2,"loops":5,"hotkeys":{"play":"Ctrl+P","record":7}}""");
            var mixed = AppSettings.Load(path);
            Assert.True(mixed.HotkeysRepaired);
            Assert.Equal(new Hotkey('P', HotkeyModifiers.Control), mixed.Hotkeys.Play);
            Assert.Equal(5, mixed.Loops);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
