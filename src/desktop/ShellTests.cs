using System.Collections.Specialized;
using System.Runtime.InteropServices;

namespace Ezdrop;

// No persistent COM registration, UAC prompt, driver change or actual file send.
static class ShellTests
{
    [DllImport("ole32.dll")]
    static extern int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid iid, out nint instance);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int DropCall(nint instance, nint data, uint keys, long point, ref uint effect);

    static void ExerciseExplorer(string[] files)
    {
        var classId = Guid.NewGuid(); // ephemeral class table entry, no registry writes
        var drop = new ShellDropTarget();
        Marshal.ThrowExceptionForHR(ShellDropTarget.CoRegisterClassObject(classId, drop, 4, 0, out uint cookie));
        try {
            var complete = new TaskCompletionSource();
            var explorer = new Thread(() => {
                try {
                    Application.OleRequired();
                    var data = new DataObject();
                    var list = new StringCollection();
                    list.AddRange(files);
                    data.SetFileDropList(list);
                    Marshal.ThrowExceptionForHR(CoCreateInstance(classId, 0, 4, typeof(IShellDropTarget).GUID, out var remote));
                    try {
                        // Call the COM ABI directly so .NET cannot unwrap our own managed object.
                        var payload = Marshal.GetComInterfaceForObject(data, typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
                        try {
                            var table = Marshal.ReadIntPtr(remote);
                            uint effect = 3;
                            foreach (int slot in new[] { 3, 6 }) { // IDropTarget.DragEnter, IDropTarget.Drop
                                var call = Marshal.GetDelegateForFunctionPointer<DropCall>(Marshal.ReadIntPtr(table, slot * nint.Size));
                                Marshal.ThrowExceptionForHR(call(remote, payload, 0, 0, ref effect));
                            }
                            if (effect != 1) throw new Exception("Explorer copy effect was not acknowledged.");
                        } finally { Marshal.Release(payload); }
                    } finally { Marshal.Release(remote); }
                    complete.TrySetResult();
                } catch (Exception e) { complete.TrySetException(e); }
            }) { IsBackground = true };
            explorer.SetApartmentState(ApartmentState.STA);
            explorer.Start();
            var done = complete.Task.WaitAsync(TimeSpan.FromSeconds(10));
            while (!done.IsCompleted) { Application.DoEvents(); Thread.Sleep(10); }
            done.GetAwaiter().GetResult();
            if (drop.Files == null || !drop.Files.SequenceEqual(files))
                throw new Exception("Explorer batch was lost or reordered.");
        } finally { ShellDropTarget.CoRevokeClassObject(cookie); }
    }

    internal static int Run()
    {
        try {
            Application.OleRequired();
            string[] files = [@"C:\照片\第一张 & (二) %1.jpeg", @"C:\文档\--configure-driver.txt"];
            ExerciseExplorer(files);
            foreach (string[] bad in new string[][] { [], ["--restore-driver"], [@"..\bad"], [@"C:\file:stream"],
                [@"\\.\pipe\test"], [@"C:\ok", "bad"], Enumerable.Repeat(files[0], 101).ToArray() }) {
                try { ShellSelection.Validate(bad); throw new Exception("Invalid file selection accepted."); }
                catch (InvalidDataException) { }
            }
            Task.Run(() => RoundTrip(files)).GetAwaiter().GetResult();
            Console.WriteLine("PASS: Explorer COM CF_HDROP, path validation, cold start, Unicode batch pipe, repeated delivery.");
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    static async Task RoundTrip(string[] files)
    {
        string name = "ezdrop.Test." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var received = new List<string[]>();
        var server = Task.CompletedTask;
        int launches = 0;
        System.Diagnostics.Process Launch()
        {
            if (++launches != 1) throw new Exception("Unexpected desktop relaunch.");
            server = ShellSelection.ListenAsync(name, paths => received.Add(paths), stop.Token);
            if (server.IsFaulted) server.GetAwaiter().GetResult();
            return System.Diagnostics.Process.GetCurrentProcess();
        }
        var many = Enumerable.Range(0, 100).Select(i => $@"C:\{new string('中', 180)}\{new string('文', 180)}\{i}.jpg").ToArray();
        try {
            // Alternate short and >32 KiB requests with no delay between clients.
            // A closed reader must not leave the single server instance busy.
            const int count = 32;
            for (int i = 0; i < count; i++) {
                var batch = i % 2 == 0 ? files : many;
                await ShellSelection.SubmitAsync(name, batch, Launch);
                if (received.Count != i + 1 || !received[i].SequenceEqual(batch))
                    throw new Exception($"Batch {i + 1} payload mismatch.");
            }
            if (launches != 1 || received.Count != count) throw new Exception("Delivery duplicated.");
        } finally {
            stop.Cancel();
            await server.WaitAsync(TimeSpan.FromSeconds(2));
        }
    }
}
