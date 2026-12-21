using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using ReTasked.Core.Helper;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Platform.Elevation;
using Xunit;

namespace ReTasked.Platform.Tests;

/// <summary>Records what the helper would inject; nothing reaches Windows.</summary>
internal sealed class FakeSink : IInputSink
{
    private readonly Lock _lock = new();
    private readonly List<InputEvent> _events = [];

    public InputEvent[] Events
    {
        get
        {
            lock (_lock)
            {
                return [.. _events];
            }
        }
    }

    public int Send(ReadOnlySpan<InputEvent> events)
    {
        lock (_lock)
        {
            _events.AddRange(events);
        }

        return events.Length;
    }
}

/// <summary>The input-helper pipe with the helper loop running in this process (so a fake sink can be used) and the server
/// expecting this test process as its client image.</summary>
public sealed class HelperPipeTests
{
    private static readonly InputEvent KeyADown = InputEvent.Key(0x41, 0x1E, false, true);

    private static string Self => Environment.ProcessPath!;

    private static HelperArgs Args(HelperPipeServer server, int parent, TimeSpan? idle = null, string? secretHex = null, int stopVk = 0) =>
        new(server.PipeName, Convert.FromHexString(secretHex ?? server.SecretHex), parent, 0x1234_5678, stopVk, idle ?? TimeSpan.FromSeconds(30));

    private static HelperThread RunHelper(HelperArgs args, IInputSink sink, int? serverPid = null) => new(() => HelperHost.Run(args, sink, serverPid ?? Environment.ProcessId));

    /// <summary>The helper loop on its own thread (it blocks on the pipe).</summary>
    private sealed class HelperThread
    {
        private readonly Thread _thread;
        private HelperExit _result;

        public HelperThread(Func<HelperExit> run)
        {
            _thread = new Thread(() => _result = run()) { IsBackground = true, Name = "test helper" };
            _thread.Start();
        }

        public HelperExit Result => _result;

        public bool Wait(TimeSpan timeout) => _thread.Join(timeout);
    }

    [Fact]
    public void M1_017_Pipe_dacl_is_user_and_administrators_network_denied()
    {
        using var server = new HelperPipeServer(Self);
        var rules = server.ReadSecurity().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var user = WindowsIdentity.GetCurrent().User!;
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);

        Assert.Contains(rules, r => r.IdentityReference.Equals(network) && r.AccessControlType == AccessControlType.Deny);
        Assert.Contains(rules, r => r.IdentityReference.Equals(user) && r.AccessControlType == AccessControlType.Allow && r.PipeAccessRights.HasFlag(PipeAccessRights.FullControl));
        Assert.Contains(rules, r => r.IdentityReference.Equals(admins) && r.AccessControlType == AccessControlType.Allow && r.PipeAccessRights.HasFlag(PipeAccessRights.ReadWrite));
        Assert.All(
            rules.Where(r => r.AccessControlType == AccessControlType.Allow),
            r => Assert.True(r.IdentityReference.Equals(user) || r.IdentityReference.Equals(admins), "unexpected allow rule for " + r.IdentityReference.Value));
    }

    [Fact]
    public void M1_017_Single_instance_pipe_refuses_a_second_server_with_the_same_name()
    {
        using var first = new HelperPipeServer(Self);
        var e = Assert.Throws<Win32Exception>(() => new HelperPipeServer(Self, first.PipeName));
        Assert.Equal(231, e.NativeErrorCode); // ERROR_PIPE_BUSY: one instance only
    }

    [Fact]
    public void M1_017_First_pipe_instance_refuses_a_squatted_name()
    {
        var name = "ReTasked-helper-squat" + Guid.NewGuid().ToString("N")[..8];
        using var squatter = new NamedPipeServerStream(name, PipeDirection.InOut, 4);
        var e = Assert.Throws<Win32Exception>(() => new HelperPipeServer(Self, name));
        Assert.Equal(5, e.NativeErrorCode); // ERROR_ACCESS_DENIED from FILE_FLAG_FIRST_PIPE_INSTANCE
    }

    [Fact]
    public void M1_002_Long_timer_conversion_keeps_the_entire_interval()
    {
        var ticks = TimeSpan.FromDays(2).Ticks;
        Assert.Equal(-ticks, Timing.HighResWaiter.RelativeTime(ticks, TimeSpan.TicksPerSecond));
    }

    [Fact]
    public void M1_017_Emergency_stop_blocks_the_next_send_even_before_the_reply()
    {
        using var server = new HelperPipeServer(Self);
        var sink = new FakeSink();
        var down = 0;
        var args = Args(server, Environment.ProcessId, stopVk: 0x7B);
        var helper = new HelperThread(() => HelperHost.Run(args, sink, Environment.ProcessId, _ => Volatile.Read(ref down) == 1));
        using (var conn = server.Accept(TimeSpan.FromSeconds(10)))
        {
            Assert.True(conn is not null, server.RejectReason);
            Assert.Equal(1, conn.Send([KeyADown]));
            Volatile.Write(ref down, 1);
            Assert.True(SpinWait.SpinUntil(() => sink.Events.Length == 2, TimeSpan.FromSeconds(3)));
            var notified = false;
            conn.StopKeyPressed += () => notified = true;
            Assert.Equal(0, conn.Send([KeyADown]));
            Assert.True(notified);
            Assert.Equal([KeyADown, KeyADown with { Down = false }], sink.Events);
        }

        Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void M2_043_Helper_watches_the_new_stop_key_after_a_change_and_never_the_old_one()
    {
        using var server = new HelperPipeServer(Self);
        var sink = new FakeSink();
        var pressed = 0;
        var args = Args(server, Environment.ProcessId, stopVk: 0x7B);
        // The fake keyboard holds the old stop key (F12) all the time; the new key (F11) only once "pressed" is set.
        var helper = new HelperThread(() => HelperHost.Run(args, sink, Environment.ProcessId, vk => vk == 0x7B || (vk == 0x7A && Volatile.Read(ref pressed) == 1)));
        using (var conn = server.Accept(TimeSpan.FromSeconds(10)))
        {
            Assert.True(conn is not null, server.RejectReason);
            Assert.True(conn.SetStopKey(0x7A));
            Thread.Sleep(100);
            Assert.True(conn.ReleaseAll()); // clears a stop seen before the change
            Assert.Equal(1, conn.Send([KeyADown]));
            Thread.Sleep(100);
            Assert.Equal(1, conn.Send([KeyADown with { Vk = 0x42 }])); // F12 is held, yet nothing stops: it is not the stop key any more
            Volatile.Write(ref pressed, 1);
            Assert.True(SpinWait.SpinUntil(() => sink.Events.Length == 4, TimeSpan.FromSeconds(3)));
            Assert.Equal(0, conn.Send([KeyADown]));
        }

        Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(HelperProtocol.EncodeStopKey(0x7A), HelperProtocol.EncodeStopKey(HelperProtocol.DecodeStopKey(HelperProtocol.EncodeStopKey(0x7A))));
        Assert.Equal(-1, HelperProtocol.DecodeStopKey(HelperProtocol.EncodeStopKey(0x100)));
        Assert.Equal(4, HelperProtocol.PayloadLength(HelperProtocol.Request(HelperCommand.SetStopKey, HelperProtocol.EncodeStopKey(0x7A)).AsSpan(0, HelperProtocol.HeaderSize)));
        Assert.Equal(-1, HelperProtocol.PayloadLength(HelperProtocol.Request(HelperCommand.SetStopKey, new byte[3]).AsSpan(0, HelperProtocol.HeaderSize)));
    }

    [Fact]
    public void M1_017_Right_secret_connects_at_identification_level_and_relays_input()
    {
        using var server = new HelperPipeServer(Self);
        var sink = new FakeSink();
        var helper = RunHelper(Args(server, Environment.ProcessId), sink);
        using (var conn = server.Accept(TimeSpan.FromSeconds(10)))
        {
            Assert.True(conn is not null, server.RejectReason);
            Assert.Equal(1, conn.ClientImpersonationLevel()); // SecurityIdentification
            Assert.True(conn.Ping());
            Assert.Equal(1, conn.Send([KeyADown]));
            Assert.True(conn.ReleaseAll());
            Assert.Equal([KeyADown, KeyADown with { Down = false }], sink.Events);
        }

        Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(HelperExit.Done, helper.Result);
    }

    [Fact]
    public void M1_017_Wrong_secret_is_rejected_and_the_server_is_spent()
    {
        using var server = new HelperPipeServer(Self);
        var helper = RunHelper(Args(server, Environment.ProcessId, secretHex: new string('A', 64)), new FakeSink());
        Assert.Null(server.Accept(TimeSpan.FromSeconds(10)));
        Assert.Equal("wrong secret", server.RejectReason);
        Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(HelperExit.Done, helper.Result);
        Assert.Throws<ObjectDisposedException>(() => server.Accept(TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void M1_017_Foreign_process_with_the_right_secret_is_rejected()
    {
        var helperExe = Path.Combine(Path.GetTempPath(), "retasked-not-the-helper-" + Guid.NewGuid().ToString("N")[..8] + ".bin");
        File.WriteAllBytes(helperExe, [1, 2, 3]);
        try
        {
            using var server = new HelperPipeServer(helperExe); // expects another image than this process
            var helper = RunHelper(Args(server, Environment.ProcessId), new FakeSink());
            Assert.Null(server.Accept(TimeSpan.FromSeconds(10)));
            Assert.Equal("the client is not the ReTasked input helper", server.RejectReason);
            Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            File.Delete(helperExe);
        }
    }

    [Fact]
    public void M1_017_Helper_exits_with_its_parent_and_releases_held_keys()
    {
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            using var server = new HelperPipeServer(Self);
            var sink = new FakeSink();
            var helper = RunHelper(Args(server, parent.Id), sink);
            using var conn = server.Accept(TimeSpan.FromSeconds(10));
            Assert.True(conn is not null, server.RejectReason);
            Assert.Equal(1, conn.Send([KeyADown]));
            parent.Kill(entireProcessTree: true);
            Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal(HelperExit.ParentExited, helper.Result);
            Assert.Equal(KeyADown with { Down = false }, sink.Events[^1]);
        }
        finally
        {
            if (!parent.HasExited)
            {
                parent.Kill(entireProcessTree: true);
            }
        }
    }

    [Fact]
    public void M1_017_Helper_exits_after_the_idle_limit_and_releases_held_keys()
    {
        using var server = new HelperPipeServer(Self);
        var sink = new FakeSink();
        var helper = RunHelper(Args(server, Environment.ProcessId, TimeSpan.FromSeconds(1)), sink);
        using var conn = server.Accept(TimeSpan.FromSeconds(10));
        Assert.True(conn is not null, server.RejectReason);
        Assert.Equal(1, conn.Send([KeyADown]));
        Assert.True(helper.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(HelperExit.Idle, helper.Result);
        Assert.Equal(KeyADown with { Down = false }, sink.Events[^1]);
        Assert.False(conn.Ping());
    }

    [Fact]
    public void M1_017_Helper_refuses_a_pipe_not_served_by_its_parent()
    {
        using var server = new HelperPipeServer(Self);
        var args = Args(server, Environment.ProcessId);
        var exit = RunHelper(args, new FakeSink(), Environment.ProcessId + 1);
        Assert.Null(server.Accept(TimeSpan.FromSeconds(3)));
        Assert.True(exit.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(HelperExit.WrongServer, exit.Result);
    }

    [Theory]
    [InlineData(new byte[] { 3, 21, 0, 0, 0 })] // Send with a length that is not a whole event
    [InlineData(new byte[] { 3, 0, 0, 0, 0 })] // empty Send
    [InlineData(new byte[] { 2, 1, 0, 0, 0 })] // Ping with a payload
    [InlineData(new byte[] { 9, 0, 0, 0, 0 })] // unknown command
    [InlineData(new byte[] { 1, 31, 0, 0, 0 })] // short secret
    public void M1_017_Malformed_frames_are_refused(byte[] header) => Assert.Equal(-1, HelperProtocol.PayloadLength(header));

    [Fact]
    public void M1_017_Events_roundtrip_and_hostile_payloads_are_refused()
    {
        InputEvent[] events = [KeyADown, InputEvent.MoveAbsolute(65535, 0), InputEvent.MoveRelative(-5, 7), InputEvent.MouseButton(Core.Model.MouseButton.X2, true), InputEvent.Wheel(-240, true)];
        var bytes = HelperProtocol.EncodeEvents(events);
        Assert.Equal(events, HelperProtocol.DecodeEvents(bytes));
        bytes[0] = 9; // unknown kind
        Assert.Null(HelperProtocol.DecodeEvents(bytes));
        Assert.Null(HelperProtocol.DecodeEvents(new byte[HelperProtocol.EventSize * 17]));
    }

    [Fact]
    public void M1_017_Helper_arguments_are_parsed_strictly()
    {
        var good = new HelperArgs("ReTasked-helper-ABC123", new byte[32], 42, 7, 0x7B, TimeSpan.FromMinutes(15));
        Assert.Equal(good with { Secret = good.Secret }, HelperArgs.Parse(good.ToArgs()) is { } p ? p with { Secret = good.Secret } : null);
        Assert.Null(HelperArgs.Parse([.. good.ToArgs(), "--extra", "1"]));
        Assert.Null(HelperArgs.Parse([.. good.ToArgs().Select(a => a == "42" ? "-1" : a)]));
        Assert.Null(HelperArgs.Parse([.. good.ToArgs().Select(a => a == "ReTasked-helper-ABC123" ? @"..\evil" : a)]));
        Assert.Null(HelperArgs.Parse([.. good.ToArgs().Select(a => a == "7" ? "0" : a)]));
    }
}
