using System.Runtime.InteropServices;

namespace CLR.Launcher.Services;

public static class SystemInfoService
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
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX stat);

    public static int TotalRamMb()
    {
        try
        {
            var stat = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref stat))
                return (int)(stat.ullTotalPhys / (1024UL * 1024UL));
        }
        catch { }
        return 8192;
    }

    /// <summary>Recommended heap: ~50% of RAM, clamped to 2..12 GB.</summary>
    public static int RecommendedMemoryMb()
    {
        var ram = TotalRamMb();
        return Math.Clamp((ram / 2) / 256 * 256, 2048, Math.Min(12288, Math.Max(2048, ram - 1024)));
    }
}
