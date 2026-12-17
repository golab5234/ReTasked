using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using ReTasked.Core.Helper;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Elevation;

/// <summary>The program's end of the input-helper pipe (the unprivileged process is the SERVER). Created with CreateNamedPipeW so the
/// flags are explicit: FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_REJECT_REMOTE_CLIENTS (System.IO.Pipes never sets it) and an explicit DACL:
/// the current user and the Administrators group (an elevated helper under Administrator Protection runs as another account whose token
/// has Administrators enabled), network logons denied. One connection attempt per server: the client process image must hash to
/// the expected helper file and the first frame must carry the one-time secret, otherwise the server is spent and closed.</summary>
public sealed unsafe class HelperPipeServer : IDisposable
{
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(3);
    private readonly byte[] _secret;
    private readonly byte[] _expectedImageHash;
    private NamedPipeServerStream? _pipe;

    /// <param name="expectedClientImage">The helper executable that is allowed to connect.</param>
    public HelperPipeServer(string expectedClientImage, string? pipeName = null)
    {
        _expectedImageHash = HashFile(expectedClientImage);
        PipeName = pipeName ?? "ReTasked-helper-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _secret = RandomNumberGenerator.GetBytes(HelperProtocol.SecretLength);
        _pipe = CreatePipe(PipeName, BuildSecurity());
    }

    public string PipeName { get; }

    /// <summary>Passed once to the helper on its command line.</summary>
    public string SecretHex => Convert.ToHexString(_secret);

    public string? RejectReason { get; private set; }

    /// <summary>The DACL of the pipe: current user full control, Administrators read/write, NETWORK denied.</summary>
    public static PipeSecurity BuildSecurity()
    {
        var security = new PipeSecurity();
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No user SID");
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return security;
    }

    /// <summary>The DACL as Windows stores it on the pipe object (for tests and the diagnostics).</summary>
    public PipeSecurity ReadSecurity() => (_pipe ?? throw new ObjectDisposedException(nameof(HelperPipeServer))).GetAccessControl();

    public static byte[] HashFile(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return SHA256.HashData(s);
    }

    /// <summary>Waits for the helper, verifies it and returns the connection; null when it timed out or was rejected (see <see cref="RejectReason"/>).</summary>
    public HelperConnection? Accept(TimeSpan timeout)
    {
        var pipe = _pipe ?? throw new ObjectDisposedException(nameof(HelperPipeServer));
        try
        {
            using (var cts = new CancellationTokenSource(timeout))
            {
                pipe.WaitForConnectionAsync(cts.Token).GetAwaiter().GetResult();
            }

            if (!Kernel32.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid))
            {
                return Reject("the client process id is not available");
            }

            var image = ProcessImage.PathOf(pid);
            if (image is null)
            {
                return Reject("the client process cannot be inspected");
            }

            if (!CryptographicOperations.FixedTimeEquals(HashFileOrEmpty(image), _expectedImageHash))
            {
                return Reject("the client is not the ReTasked input helper");
            }

            var header = new byte[HelperProtocol.HeaderSize];
            var secret = new byte[HelperProtocol.SecretLength];
            using (var cts = new CancellationTokenSource(HelloTimeout))
            {
                pipe.ReadExactlyAsync(header, cts.Token).AsTask().GetAwaiter().GetResult();
                if ((HelperCommand)header[0] != HelperCommand.Hello || HelperProtocol.PayloadLength(header) != HelperProtocol.SecretLength)
                {
                    return Reject("the first frame is not a greeting");
                }

                pipe.ReadExactlyAsync(secret, cts.Token).AsTask().GetAwaiter().GetResult();
            }

            if (!HelperProtocol.SecretMatches(_secret, secret))
            {
                return Reject("wrong secret");
            }

            pipe.Write(HelperProtocol.Reply(HelperStatus.Ok, 0));
            pipe.Flush();
            _pipe = null; // owned by the connection now
            return new HelperConnection(pipe, (int)pid);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            return Reject(e is OperationCanceledException ? "no connection in time" : "pipe error: " + e.GetType().Name);
        }
    }

    public void Dispose()
    {
        _pipe?.Dispose();
        _pipe = null;
    }

    private static byte[] HashFileOrEmpty(string path)
    {
        try
        {
            return HashFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static NamedPipeServerStream CreatePipe(string name, PipeSecurity security)
    {
        var descriptor = security.GetSecurityDescriptorBinaryForm();
        fixed (byte* sd = descriptor)
        {
            var attributes = new Kernel32.SecurityAttributes { Length = sizeof(Kernel32.SecurityAttributes), SecurityDescriptor = sd, InheritHandle = 0 };
            SafePipeHandle handle = Kernel32.CreateNamedPipe(
                @"\\.\pipe\" + name,
                Kernel32.PipeAccessDuplex | Kernel32.FileFlagFirstPipeInstance | Kernel32.FileFlagOverlapped,
                Kernel32.PipeTypeByte | Kernel32.PipeReadModeByte | Kernel32.PipeWait | Kernel32.PipeRejectRemoteClients,
                1,
                4096,
                4096,
                0,
                &attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error, "CreateNamedPipe failed for the input helper pipe");
            }

            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
    }

    private HelperConnection? Reject(string reason)
    {
        RejectReason = reason;
        Dispose(); // one attempt per server and secret
        return null;
    }
}

/// <summary>Image path of another process (PROCESS_QUERY_LIMITED_INFORMATION).</summary>
public static unsafe class ProcessImage
{
    public static string? PathOf(uint pid)
    {
        var process = Kernel32.OpenProcess(Kernel32.ProcessQueryLimitedInformation, false, pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            var path = stackalloc char[1024];
            uint size = 1024;
            return Kernel32.QueryFullProcessImageNameW(process, 0, path, ref size) ? new string(path, 0, (int)size) : null;
        }
        finally
        {
            Kernel32.CloseHandle(process);
        }
    }
}
