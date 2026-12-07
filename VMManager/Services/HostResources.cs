using System;
using System.IO;
using System.Runtime.InteropServices;

namespace VMManager.Services
{
    public sealed record HostInfo(
        int LogicalCpus,
        double TotalMemoryGiB,
        double FreeMemoryGiB,
        double? FreeDiskGiB);

    public static class HostResources
    {
        private const double GiB = 1024.0 * 1024 * 1024;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        public static HostInfo Read(string vmDirectory)
        {
            var memory = new MemoryStatus
            {
                Length = (uint)Marshal.SizeOf<MemoryStatus>()
            };

            bool ok = GlobalMemoryStatusEx(ref memory);

            return new HostInfo(
                Environment.ProcessorCount,
                ok ? memory.TotalPhysical / GiB : 0,
                ok ? memory.AvailablePhysical / GiB : 0,
                FreeDisk(vmDirectory));
        }

        private static double? FreeDisk(string directory)
        {
            try
            {
                string? root = Path.GetPathRoot(directory);

                return string.IsNullOrEmpty(root)
                    ? null
                    : new DriveInfo(root).AvailableFreeSpace / GiB;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }
    }
}
