using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Ezdrop;

// Inspect Windows PnP only at startup and on hardware notifications. Do not
// enumerate wireless peers or touch the Bluetooth function of the dongle.
sealed record UsbAdapter(string Id, bool Configured)
{
    const string Prefix = @"USB\VID_0BDA&PID_C820&MI_02\";
    const uint PresentUsb = 0x101; // CM_GETIDLIST_FILTER_PRESENT | ENUMERATOR
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, uint length, uint flags);

    public static UsbAdapter Missing { get; } = new("", false);
    public static UsbAdapter Multiple { get; } = new("*", false);
    public bool Single => this != Missing && this != Multiple;
    internal static UsbAdapter Select(IEnumerable<string> ids, Func<string, string?> service)
    {
        var matches = ids.Where(id => id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length switch {
            0 => Missing,
            1 => new(matches[0], string.Equals(service(matches[0]), "WinUSB", StringComparison.OrdinalIgnoreCase)),
            _ => Multiple
        };
    }
    public static UsbAdapter? Current()
    {
        for (int retry = 0; retry < 3; retry++) {
            if (CM_Get_Device_ID_List_SizeW(out uint size, "USB", PresentUsb) != 0) continue;
            var ids = new char[size];
            if (CM_Get_Device_ID_ListW("USB", ids, size, PresentUsb) != 0) continue;
            try {
                return Select(new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries), id =>
                    Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" + id, "Service", null) as string);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return null;
    }
}
