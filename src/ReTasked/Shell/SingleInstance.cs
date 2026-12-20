using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace ReTasked.Shell;

/// <summary>One instance per user and session: a named mutex in the Local\ namespace; a second start hands its file arguments to the
/// first over a current-user-only pipe and exits.</summary>
public sealed class SingleInstance : IDisposable
{
    private const int MaxMessage = 64 * 1024;
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _listener;

    /// <param name="id">Base name; the user SID is mixed in so other users on the same computer never collide.</param>
    public SingleInstance(string id = "ReTasked")
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? "nouser";
        var tag = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..16];
        _pipeName = id + "-open-" + tag;
        _mutex = new Mutex(true, @"Local\" + id + "-" + tag, out var createdNew);
        IsFirst = createdNew;
    }

    public bool IsFirst { get; }

    /// <summary>Arguments handed over by a later start (on a background thread).</summary>
    public event Action<string[]>? Received;

    public void StartListening()
    {
        if (!IsFirst || _listener is not null)
        {
            return;
        }

        _listener = new Thread(Listen) { IsBackground = true, Name = "ReTasked single instance" };
        _listener.Start();
    }

    /// <summary>Second instance: sends the arguments to the first. False when the first did not take them in time.</summary>
    public bool SendToFirst(string[] args, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect((int)timeout.TotalMilliseconds);
            // The running copy has its own working folder: hand over full paths.
            var bytes = Encoding.UTF8.GetBytes(string.Join('\n', args.Select(FullPath)));
            if (bytes.Length > MaxMessage)
            {
                return false;
            }

            pipe.Write(bytes);
            pipe.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string FullPath(string arg)
    {
        if (arg.StartsWith("--", StringComparison.Ordinal))
        {
            return arg;
        }

        try
        {
            return Path.GetFullPath(arg);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return arg;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener?.Join(TimeSpan.FromSeconds(2));
        if (IsFirst)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _cts.Dispose();
    }

    private void Listen()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.WaitForConnectionAsync(_cts.Token).GetAwaiter().GetResult();
                using var buffer = new MemoryStream();
                var chunk = new byte[4096];
                int n;
                while ((n = pipe.ReadAsync(chunk, _cts.Token).AsTask().GetAwaiter().GetResult()) > 0 && buffer.Length <= MaxMessage)
                {
                    buffer.Write(chunk, 0, n);
                }

                if (buffer.Length is > 0 and <= MaxMessage)
                {
                    var args = Encoding.UTF8.GetString(buffer.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    Received?.Invoke(args);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                // a broken client; keep listening
            }
        }
    }
}
