using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

public sealed class PrivacyGenerationTests
{
    [Fact]
    public void M2_037_A_late_focus_answer_from_the_previous_recording_does_not_release_keys_typed_in_a_password_field()
    {
        // Recording 1 starts in a normal field; the focus check is slow and the owner stops at once.
        var first = new PrivacyGate(1000, 0);
        var lateGeneration = first.Generation;

        // Recording 2 starts right away with the focus in a password field.
        var committed = new List<HookRecord>();
        var second = new PrivacyGate(1000, 100, firstGeneration: first.Generation + 1) { HookOut = committed.Add };
        second.AddHook(HookRecord.Key(120, 0x41, 0x1E, down: true), 120);
        second.AddHook(HookRecord.Key(130, 0x41, 0x1E, down: false), 130);

        // The answer for recording 1 (the normal field) arrives now.
        second.Classified(140, FocusClass.Normal, lateGeneration);
        second.Pump(400);
        Assert.DoesNotContain(committed, r => r.Kind == HookKind.Key);

        // The real answer for recording 2.
        second.Classified(450, FocusClass.Password, second.Generation);
        second.Pump(800);
        Assert.DoesNotContain(committed, r => r.Kind == HookKind.Key);
    }
}
