using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using ReTasked.Core.Helper;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Platform.Input;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Elevation;

/// <param name="PipeName">Pipe created by the program.</param>
/// <param name="Secret">One-time secret (32 bytes).</param>
/// <param name="ParentPid">The program; the helper exits when it exits and only talks to a pipe served by it.</param>
/// <param name="Nonce">The program's playback signature, so its hooks never record the helper's input.</param>
/// <param name="StopVk">Emergency stop key polled by the helper (0 = none).</param>
/// <param name="Idle">The helper exits after this long without a command.</param>
public sealed record HelperArgs(string PipeName, byte[] Secret, int ParentPid, uint Nonce, int StopVk, TimeSpan Idle)
{
    public static readonly TimeSpan DefaultIdle = TimeSpan.FromMinutes(15);

    public string[] ToArgs() =>
    [
        "--pipe", PipeName, "--secret", Convert.ToHexString(Secret), "--parent", Num(ParentPid), "--nonce", Num(Nonce),
        "--stop-vk", Num(StopVk), "--idle-seconds", Num((long)Idle.TotalSeconds),
    ];

    /// <summary>Strict parser: every option once, nothing else; null when anything is wrong.</summary>
    public static HelperArgs? Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length % 2 != 0)
        {
            return null;
        }

        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!d.TryAdd(args[i], args[i + 1]))
            {
                return null;
            }
        }

        string[] known = ["--pipe", "--secret", "--parent", "--nonce", "--stop-vk", "--idle-seconds"];
        if (d.Keys.Any(k => !known.Contains(k)) || !d.TryGetValue("--pipe", out var pipe) || !d.TryGetValue("--secret", out var hex)
            || pipe.Length is < 8 or > 100 || pipe.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            return null;
        }

        byte[] secret;
        try
        {
            secret = Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }

        return secret.Length == HelperProtocol.SecretLength
            && Int(d, "--parent", out var parent) && parent > 0
            && UInt(d, "--nonce", out var nonce) && nonce != 0
            && Int(d, "--stop-vk", out var stopVk) && stopVk is >= 0 and <= 0xFF
            && Int(d, "--idle-seconds", out var idle) && idle is >= 1 and <= 86_400
            ? new HelperArgs(pipe, secret, parent, nonce, stopVk, TimeSpan.FromSeconds(idle))
            : null;
    }

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static bool Int(Dictionary<string, string> d, string key, out int value)
    {
        value = 0;
        return d.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool UInt(Dictionary<string, string> d, string key, out uint value)
    {
        value = 0;
        return d.TryGetValue(key, out var s) && uint.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>Exit codes of the helper process.</summary>
public enum HelperExit
{
    Done = 0,
    BadArguments = 2,
    NoParent = 3,
    NoPipe = 4,
    WrongServer = 5,
    Refused = 6,
    Idle = 7,
    ParentExited = 8,
    ProtocolError = 9,
}

/// <summary>The input helper's whole job: connect at the Identification impersonation level, check that the pipe is served by the parent
/// process, greet with the secret, then serve Ping / Send / ReleaseAll / Stop. It polls the emergency stop key itself (hooks of the
/// unprivileged program do not see input for elevated windows), exits when the parent exits or after the idle limit, and releases
/// everything it pressed on every exit path. It never reads or writes files.</summary>
public static class HelperHost
{
    public static HelperExit Run(HelperArgs args, IInputSink? sink = null) => Run(args, sink, args?.ParentPid ?? 0);

    /// <param name="serverPid">Tests only: the process that must serve the pipe (normally the parent).</param>
    /// <param name="stopProbe">Tests only: is this stop key down now (instead of GetAsyncKeyState).</param>
    internal static HelperExit Run(HelperArgs args, IInputSink? sink, int serverPid, Func<int, bool>? stopProbe = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        var parent = Kernel32.OpenProcess(Kernel32.Synchronize, false, (uint)args.ParentPid);
        if (parent == 0)
        {
            return HelperExit.NoParent;
        }

        sink ??= new SendInputSink(new InputSignature(args.Nonce));
        var held = new HeldInputSet();
        using var stop = new StopFlag();
        using var exit = new CancellationTokenSource();
        var stopKeyPressed = 0;
        var stopVk = args.StopVk;
        bool StopDown() => Volatile.Read(ref stopVk) is var vk && vk != 0 && (stopProbe?.Invoke(vk) ?? (User32.GetAsyncKeyState(vk) & 0x8000) != 0);
        var reason = HelperExit.Done;
        var watcher = new Thread(() =>
        {
            if (Kernel32.WaitForSingleObject(parent, uint.MaxValue) == 0 && !exit.IsCancellationRequested)
            {
                reason = HelperExit.ParentExited;
                exit.Cancel();
            }
        })
        { IsBackground = true, Name = "ReTasked helper parent watch" };
        var poller = new Thread(() =>
        {
            var wasDown = false;
            while (!exit.IsCancellationRequested)
            {
                var down = StopDown();
                if (down && !wasDown)
                {
                    stop.Request(StopMode.Immediately, "Emergency stop key");
                    Interlocked.Exchange(ref stopKeyPressed, 1);
                    held.ReleaseAll(sink, NoPhysicalKeys.Instance);
                }

                wasDown = down;
                exit.Token.WaitHandle.WaitOne(10);
            }
        })
        { IsBackground = true, Name = "ReTasked helper stop key" };

        try
        {
            using var pipe = new NamedPipeClientStream(".", args.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try
            {
                pipe.Connect(5000);
            }
            catch (Exception e) when (e is TimeoutException or IOException)
            {
                return HelperExit.NoPipe;
            }

            if (!Kernel32.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var actualServer) || actualServer != serverPid)
            {
                return HelperExit.WrongServer;
            }

            watcher.Start();
            poller.Start();
            pipe.Write(HelperProtocol.Request(HelperCommand.Hello, args.Secret));
            pipe.Flush();
            var reply = new byte[HelperProtocol.ReplySize];
            if (!Read(pipe, reply, TimeSpan.FromSeconds(3), exit.Token) || !HelperProtocol.ReadReply(reply).Status.HasFlag(HelperStatus.Ok))
            {
                return reason == HelperExit.ParentExited ? reason : HelperExit.Refused;
            }

            var header = new byte[HelperProtocol.HeaderSize];
            while (true)
            {
                if (!Read(pipe, header, args.Idle, exit.Token))
                {
                    return exit.IsCancellationRequested ? reason : HelperExit.Idle;
                }

                var length = HelperProtocol.PayloadLength(header);
                if (length < 0)
                {
                    return HelperExit.ProtocolError;
                }

                var payload = new byte[length];
                if (length > 0 && !Read(pipe, payload, TimeSpan.FromSeconds(2), exit.Token))
                {
                    return HelperExit.ProtocolError;
                }

                var value = 0;
                var ok = true;
                switch ((HelperCommand)header[0])
                {
                    case HelperCommand.Ping:
                        break;
                    case HelperCommand.Send:
                        if (stop.IsSet)
                        {
                            break;
                        }

                        var events = HelperProtocol.DecodeEvents(payload);
                        if (events is null)
                        {
                            return HelperExit.ProtocolError;
                        }

                        var counting = new CountingSink(sink);
                        ok = held.Send(counting, events, stop);
                        value = ok ? events.Length : counting.Accepted;
                        ok = true;
                        break;
                    case HelperCommand.ReleaseAll:
                        held.ReleaseAll(sink, NoPhysicalKeys.Instance);
                        if (stop.IsSet && !StopDown())
                        {
                            stop.Reset();
                        }
                        break;
                    case HelperCommand.SetStopKey:
                        var newKey = HelperProtocol.DecodeStopKey(payload);
                        if (newKey < 0)
                        {
                            return HelperExit.ProtocolError;
                        }

                        Volatile.Write(ref stopVk, newKey);
                        break;
                    case HelperCommand.Stop:
                        held.ReleaseAll(sink, NoPhysicalKeys.Instance);
                        pipe.Write(HelperProtocol.Reply(HelperStatus.Ok, 0));
                        pipe.Flush();
                        return HelperExit.Done;
                    default:
                        return HelperExit.ProtocolError;
                }

                var status = (ok ? HelperStatus.Ok : HelperStatus.None) | (Interlocked.Exchange(ref stopKeyPressed, 0) == 1 ? HelperStatus.StopKeyPressed : HelperStatus.None);
                pipe.Write(HelperProtocol.Reply(status, value));
                pipe.Flush();
            }
        }
        catch (IOException)
        {
            return reason == HelperExit.ParentExited ? reason : HelperExit.ProtocolError;
        }
        finally
        {
            exit.Cancel();
            if (poller.IsAlive)
            {
                poller.Join();
            }

            held.ReleaseAll(sink, NoPhysicalKeys.Instance);
            Kernel32.CloseHandle(parent);
        }
    }

    private static bool Read(PipeStream pipe, byte[] buffer, TimeSpan timeout, CancellationToken exit)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(exit);
        cts.CancelAfter(timeout);
        try
        {
            pipe.ReadExactlyAsync(buffer, cts.Token).AsTask().GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false; // EndOfStreamException (pipe closed) propagates as an IOException
        }
    }

    private sealed class CountingSink(IInputSink inner) : IInputSink
    {
        public int Accepted { get; private set; }

        public int Send(ReadOnlySpan<InputEvent> events)
        {
            Accepted = inner.Send(events);
            return Accepted;
        }
    }
}
