using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinBurnLab.Services;

public readonly record struct MemoryStatusSnapshot(
    ulong TotalPhysicalBytes,
    ulong AvailablePhysicalBytes,
    uint MemoryLoadPercent);

public static class NativeMemoryHelper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static bool TryQueryPhysicalMemory(out MemoryStatusSnapshot snapshot)
    {
        MEMORYSTATUSEX status = new()
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
        };

        if (!GlobalMemoryStatusEx(ref status))
        {
            snapshot = default;
            return false;
        }

        snapshot = new MemoryStatusSnapshot(
            TotalPhysicalBytes: status.ullTotalPhys,
            AvailablePhysicalBytes: status.ullAvailPhys,
            MemoryLoadPercent: status.dwMemoryLoad);
        return true;
    }

    public static MemoryStatusSnapshot QueryPhysicalMemory()
    {
        if (!TryQueryPhysicalMemory(out MemoryStatusSnapshot snapshot))
        {
            int errorCode = Marshal.GetLastWin32Error();
            throw new Win32Exception(errorCode, "GlobalMemoryStatusEx 呼叫失敗，無法取得實體記憶體狀態。");
        }

        return snapshot;
    }
}
