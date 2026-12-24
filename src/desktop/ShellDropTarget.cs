using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Ezdrop;

// Classic Explorer verbs normally expand %1 per file. An out-of-process
// IDropTarget receives one CF_HDROP for the whole selection, including paths
// that in aggregate would exceed the CreateProcess command-line limit.
[ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid iid, out nint instance);
    [PreserveSig] int LockServer(int locked);
}

[ComVisible(true), Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellDropTarget
{
    [PreserveSig] int DragEnter(ComDataObject data, uint keys, long point, ref uint effect);
    [PreserveSig] int DragOver(uint keys, long point, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop(ComDataObject data, uint keys, long point, ref uint effect);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ShellDropTarget : IShellClassFactory, IShellDropTarget
{
    // Keep in sync with installer/ezdrop.iss.
    internal static readonly Guid ClassId = new("6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7");
    [DllImport("ole32.dll")]
    internal static extern int CoRegisterClassObject(in Guid classId, [MarshalAs(UnmanagedType.IUnknown)] object factory,
        uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll")]
    internal static extern int CoRevokeClassObject(uint cookie);
    [DllImport("ole32.dll")]
    static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFile(nint drop, uint index, StringBuilder? path, uint capacity);

    internal string[]? Files { get; private set; }
    string? failure;

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        nint unknown = Marshal.GetIUnknownForObject(this);
        try { return Marshal.QueryInterface(unknown, in iid, out instance); }
        finally { Marshal.Release(unknown); }
    }

    public int LockServer(int locked) => 0;
    public int DragEnter(ComDataObject data, uint keys, long point, ref uint effect) => DragOver(keys, point, ref effect);
    public int DragOver(uint keys, long point, ref uint effect) { effect = 1; return 0; } // COPY only
    public int DragLeave() => 0;

    public int Drop(ComDataObject data, uint keys, long point, ref uint effect)
    {
        effect = 0;
        if (Files != null || failure != null) return 0;
        try {
            var format = new FORMATETC { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
            data.GetData(ref format, out var medium);
            try {
                uint count = DragQueryFile(medium.unionmember, uint.MaxValue, null, 0);
                if (count is < 1 or > ShellSelection.MaxFiles) throw new InvalidDataException("每次请选择 1～100 个文件。");
                string[] files = new string[count];
                for (uint i = 0; i < count; i++) {
                    uint length = DragQueryFile(medium.unionmember, i, null, 0);
                    if (length is 0 or > 32767) throw new InvalidDataException("无法读取所选文件的路径。");
                    var path = new StringBuilder((int)length + 1);
                    if (DragQueryFile(medium.unionmember, i, path, length + 1) != length)
                        throw new InvalidDataException("所选文件已变化，请重新选择。");
                    files[i] = path.ToString();
                }
                ShellSelection.Validate(files);
                Files = files;
                effect = 1;
            } finally { ReleaseStgMedium(ref medium); }
        } catch (Exception e) {
            failure = e is InvalidDataException ? e.Message : "请从资源管理器选择已保存的文件。";
        }
        return 0;
    }

    internal static int Run()
    {
        Application.OleRequired();
        var target = new ShellDropTarget();
        int result = CoRegisterClassObject(ClassId, target, 4, 0, out uint cookie); // local server, single use
        if (result < 0) return result;
        try {
            long started = Environment.TickCount64;
            using var timer = new System.Windows.Forms.Timer { Interval = 100 };
            timer.Tick += (_, _) => {
                if (target.Files != null || target.failure != null || Environment.TickCount64 - started >= 15000)
                    Application.ExitThread();
            };
            timer.Start();
            Application.Run();
        } finally { CoRevokeClassObject(cookie); }
        if (target.Files != null) return ShellSelection.Forward(target.Files);
        if (target.failure != null) MessageBox.Show(target.failure, "通过 ezdrop 投送");
        return 1;
    }
}
