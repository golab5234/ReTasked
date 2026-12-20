using System.IO;
using ReTasked.Storage;
using Xunit;

namespace ReTasked.Tests;

public sealed class SettingsSafetyTests
{
    [Fact]
    public void M2_035_A_duplicate_key_does_not_stop_the_program_from_starting()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-dup-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"schemaVersion":1,"loops":2,"loops":3}""");
            var s = AppSettings.Load(path);
            Assert.True(s.RecoveredFromCorruption);
            Assert.True(File.Exists(path + ".bak"));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void M2_035_A_briefly_locked_file_is_not_replaced_by_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-lock-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"schemaVersion":1,"loops":7,"theme":"light"}""");
            AppSettings s;
            using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // A dedicated thread: a busy thread pool on a build machine must not keep the file locked longer.
                var unlock = new Thread(() =>
                {
                    Thread.Sleep(150);
                    held.Dispose();
                });
                unlock.Start();
                s = AppSettings.Load(path);
                unlock.Join();
            }

            Assert.Equal(7, s.Loops);
            Assert.False(s.RecoveredFromCorruption);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void M2_035_Settings_that_stay_unreadable_are_never_overwritten()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-locked-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            const string original = """{"schemaVersion":1,"loops":7}""";
            File.WriteAllText(path, original);
            AppSettings s;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                s = AppSettings.Load(path);
            }

            s.Loops = 1;
            s.Save(path);
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}
