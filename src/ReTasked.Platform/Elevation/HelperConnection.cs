using System.IO.Pipes;
using ReTasked.Core.Helper;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;

namespace ReTasked.Platform.Elevation;

/// <summary>A verified connection to the elevated input helper. As an <see cref="IInputSink"/> it sends playback input through the
/// helper; any pipe error counts as "nothing accepted" (playback then stops as blocked) and marks the connection dead.</summary>
public sealed class HelperConnection : IInputSink, IDisposable
{
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(2);
    private readonly NamedPipeServerStream _pipe;
    private readonly Lock _lock = new();
    private volatile bool _alive = true;

    internal HelperConnection(NamedPipeServerStream pipe, int helperProcessId)
    {
        _pipe = pipe;
        HelperProcessId = helperProcessId;
    }

    public int HelperProcessId { get; }

    public bool IsAlive => _alive && _pipe.IsConnected;

    /// <summary>The helper reported the emergency stop key (it already released what it held). Raised on the calling thread.</summary>
    public event Action? StopKeyPressed;

    public bool Ping() => Call(HelperCommand.Ping, default).Status.HasFlag(HelperStatus.Ok);

    public bool ReleaseAll() => Call(HelperCommand.ReleaseAll, default).Status.HasFlag(HelperStatus.Ok);

    /// <summary>Tells the helper the new emergency stop key (0 = none); it polls that key from now on.</summary>
    public bool SetStopKey(int vk) => Call(HelperCommand.SetStopKey, HelperProtocol.EncodeStopKey(vk)).Status.HasFlag(HelperStatus.Ok);

    public int Send(ReadOnlySpan<InputEvent> events)
    {
        var sent = 0;
        while (sent < events.Length)
        {
            var batch = events.Slice(sent, Math.Min(HelperProtocol.MaxBatch, events.Length - sent));
            var (status, accepted) = Call(HelperCommand.Send, HelperProtocol.EncodeEvents(batch));
            if (!status.HasFlag(HelperStatus.Ok))
            {
                return sent;
            }

            sent += Math.Clamp(accepted, 0, batch.Length);
            if (accepted < batch.Length)
            {
                return sent;
            }
        }

        return sent;
    }

    /// <summary>The impersonation level the helper granted (SECURITY_IMPERSONATION_LEVEL: 1 = Identification is expected), -1 when
    /// it cannot be read. Runs on a fresh thread and always reverts.</summary>
    public unsafe int ClientImpersonationLevel()
    {
        var level = -1;
        var t = new Thread(() =>
        {
            lock (_lock)
            {
                if (!Native.Advapi32.ImpersonateNamedPipeClient(_pipe.SafePipeHandle))
                {
                    return;
                }

                try
                {
                    if (Native.Advapi32.OpenThreadToken(Native.Kernel32.GetCurrentThread(), Native.Advapi32.TokenQuery, true, out var token))
                    {
                        int value;
                        if (Native.Advapi32.GetTokenInformation(token, Native.Advapi32.TokenImpersonationLevelClass, &value, sizeof(int), out _))
                        {
                            level = value;
                        }

                        Native.Kernel32.CloseHandle(token);
                    }
                }
                finally
                {
                    Native.Advapi32.RevertToSelf();
                }
            }
        })
        { IsBackground = true };
        t.Start();
        t.Join();
        return level;
    }

    /// <summary>Asks the helper to release everything and exit, then closes the pipe.</summary>
    public void Dispose()
    {
        if (_alive)
        {
            Call(HelperCommand.Stop, default);
        }

        _alive = false;
        _pipe.Dispose();
    }

    private (HelperStatus Status, int Value) Call(HelperCommand command, ReadOnlySpan<byte> payload)
    {
        lock (_lock)
        {
            if (!_alive)
            {
                return (HelperStatus.None, 0);
            }

            try
            {
                _pipe.Write(HelperProtocol.Request(command, payload));
                _pipe.Flush();
                var reply = new byte[HelperProtocol.ReplySize];
                using var cts = new CancellationTokenSource(ReplyTimeout);
                _pipe.ReadExactlyAsync(reply, cts.Token).AsTask().GetAwaiter().GetResult();
                var r = HelperProtocol.ReadReply(reply);
                if (r.Status.HasFlag(HelperStatus.StopKeyPressed))
                {
                    StopKeyPressed?.Invoke();
                }

                return r;
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                _alive = false;
                return (HelperStatus.None, 0);
            }
        }
    }
}
