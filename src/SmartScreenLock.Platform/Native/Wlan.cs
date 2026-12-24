using System.Runtime.InteropServices;

namespace SmartScreenLock.Platform.Native;

internal static partial class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct WlanInterfaceInfo
    {
        public Guid Id;
        public fixed char Description[256];
        public int State;
    }

    // WLAN_CONNECTION_ATTRIBUTES through wlanAssociationAttributes.dot11Ssid.
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ConnectionPrefix
    {
        public int State, Mode;
        public fixed char ProfileName[256];
        public uint Length;
        public fixed byte Ssid[32];
    }

    [LibraryImport("wlanapi")]
    internal static partial uint WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint handle);
    [LibraryImport("wlanapi")]
    internal static partial uint WlanEnumInterfaces(nint handle, nint reserved, out nint list);
    [LibraryImport("wlanapi")]
    internal static partial uint WlanQueryInterface(nint handle, in Guid id, int opcode, nint reserved,
        out uint size, out nint data, nint valueType);
    [LibraryImport("wlanapi")]
    internal static partial void WlanFreeMemory(nint memory);
    [LibraryImport("wlanapi")]
    internal static partial uint WlanCloseHandle(nint handle, nint reserved);
}
