using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ezdrop;

// Explorer runs at normal integrity. The desktop runs elevated. Keep the original
// file list in memory across UAC, never in a shell command or a temporary file.
static class ShellSelection
{
    internal const int MaxFiles = 100;
    const int MaxBytes = MaxFiles * 32768 * 2;
    static readonly Encoding Wire = new UnicodeEncoding(false, false, true);
    static readonly SecurityIdentifier User = WindowsIdentity.GetCurrent().User!;
    static readonly int SessionId = Process.GetCurrentProcess().SessionId;
    internal static string PipeName => $"ezdrop.Share.{SessionId}.{User.Value}";

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientSessionId(SafePipeHandle handle, out uint id);
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerSessionId(SafePipeHandle handle, out uint id);
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint id);
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(uint pid);

    internal static void Validate(string[] paths)
    {
        if (paths.Length is < 1 or > MaxFiles) throw new InvalidDataException("每次请选择 1～100 个文件。");
        foreach (string path in paths) {
            if (path.Length is 0 or > 32767 || !Path.IsPathFullyQualified(path)
                || path.StartsWith(@"\\.\") || path.StartsWith(@"\\?\")
                || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                || path.IndexOf(':', 2) >= 0 || path != Path.GetFullPath(path))
                throw new InvalidDataException("文件路径无效，请从资源管理器重新选择。");
        }
    }

    static NamedPipeServerStream Server(string name)
    {
        var acl = new PipeSecurity();
        acl.SetOwner(User);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, acl);
    }

    internal static async Task ListenAsync(string name, Action<string[]> deliver, CancellationToken stop)
    {
        using var pipe = Server(name);
        while (!stop.IsCancellationRequested) {
            bool accepted = false;
            try {
                await pipe.WaitForConnectionAsync(stop);
                accepted = true;
                if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out uint session) || session != SessionId) continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var header = new byte[4];
                await pipe.ReadExactlyAsync(header, timeout.Token);
                int length = BitConverter.ToInt32(header);
                if (length is < 2 or > MaxBytes || length % 2 != 0) continue;
                var data = new byte[length];
                await pipe.ReadExactlyAsync(data, timeout.Token);
                var paths = Wire.GetString(data).Split('\0', MaxFiles + 1);
                Validate(paths);
                deliver(paths); // Only stage the selection. The user still chooses the recipient.
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
                // DisconnectNamedPipe discards bytes still waiting for the client.
                // Let the sender close its end after consuming the acknowledgement.
                if (await pipe.ReadAsync(header.AsMemory(0, 1), timeout.Token) != 0) continue;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException
                or InvalidOperationException or OperationCanceledException or NotSupportedException) {
                if (stop.IsCancellationRequested) return;
            }
            finally {
                // EOF can mark the managed stream Broken before this continuation
                // runs. Windows still requires DisconnectNamedPipe for this instance
                // before the next ConnectNamedPipe, even when IsConnected is false.
                if (accepted) {
                    try { pipe.Disconnect(); } catch (IOException) { }
                }
            }
        }
    }

    static Process StartDesktop()
    {
        string root = AppContext.BaseDirectory;
        string manager = Path.Combine(root, "Manage-ezdrop.ps1");
        var start = new ProcessStartInfo(Path.Combine(root, "ezdrop.exe")) {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = root
        };
        if (File.Exists(manager)) {
            start.FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            start.WindowStyle = ProcessWindowStyle.Hidden;
            foreach (string arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", manager, "-Action", "Open" })
                start.ArgumentList.Add(arg);
        }
        return Process.Start(start) ?? throw new IOException("ezdrop 未启动。");
    }

    internal static async Task SubmitAsync(string name, string[] paths, Func<Process> launch)
    {
        Validate(paths);
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try { await pipe.ConnectAsync(400); }
        catch (TimeoutException) {
            using var process = launch();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            while (!pipe.IsConnected) {
                try { await pipe.ConnectAsync(500, deadline.Token); }
                catch (TimeoutException) {
                    if (!process.HasExited) continue;
                    if (process.ExitCode != 0) throw new IOException("ezdrop 启动未完成。");
                    // The setup manager exits just before the desktop opens its pipe.
                    await pipe.ConnectAsync(8000, deadline.Token);
                }
            }
        }
        // CurrentUserOnly compares the token's default owner (often BUILTIN\Administrators
        // after elevation). The server explicitly sets the individual user's SID instead.
        if (!User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))
            || !GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint session) || session != SessionId)
            throw new UnauthorizedAccessException("ezdrop 与当前用户不匹配。");
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) && pid != Environment.ProcessId)
            AllowSetForegroundWindow(pid);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        byte[] data = Wire.GetBytes(string.Join('\0', paths));
        await pipe.WriteAsync(BitConverter.GetBytes(data.Length), timeout.Token);
        await pipe.WriteAsync(data, timeout.Token);
        byte[] ack = new byte[1];
        await pipe.ReadExactlyAsync(ack, timeout.Token);
        if (ack[0] != 1) throw new IOException("ezdrop 未收到文件列表。");
    }

    internal static int Forward(string[] paths)
    {
        try {
            Task.Run(() => SubmitAsync(PipeName, paths, StartDesktop)).GetAwaiter().GetResult();
            return 0;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return 1; } // UAC cancelled
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or Win32Exception or OperationCanceledException or NotSupportedException) {
            MessageBox.Show(e is InvalidDataException ? e.Message : "文件未能交给 ezdrop。请先打开 ezdrop，再重新选择文件。",
                "通过 ezdrop 投送", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
    }
}
