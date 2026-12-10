using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Pomona.Services
{
    public sealed record HostInfo(
        int LogicalCpus,
        double TotalMemoryGiB,
        double FreeMemoryGiB,
        double? FreeDiskGiB,
        // Hızlı çekirdeklerin iş parçacığı sayısı; çekirdekler eşitse veya okunamazsa 0.
        int PerformanceThreads = 0);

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
                FreeDisk(vmDirectory),
                ReadPerformanceThreads());
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLogicalProcessorInformationEx(int relationship, byte[]? buffer, ref int length);

        private static int ReadPerformanceThreads()
        {
            const int processorCore = 0;
            int length = 0;
            GetLogicalProcessorInformationEx(processorCore, null, ref length);
            var buffer = new byte[length];

            if (length == 0 || !GetLogicalProcessorInformationEx(processorCore, buffer, ref length))
                return 0;

            var cores = new List<(byte Class, int Threads)>();

            // Kayıt: ..., boyut (4), bayraklar (8), verimlilik sınıfı (9), ..., iş parçacığı maskesi (32)
            for (int offset = 0; offset < length; offset += BitConverter.ToInt32(buffer, offset + 4))
            {
                cores.Add((buffer[offset + 9], BitOperations.PopCount(BitConverter.ToUInt64(buffer, offset + 32))));
            }

            int fastest = cores.Max(c => c.Class);

            return cores.All(c => c.Class == fastest)
                ? 0
                : cores.Where(c => c.Class == fastest).Sum(c => c.Threads);
        }

        /// <summary>Disk dolarken sanal disk büyüyemez ve misafirin dosya sistemi bozulabilir.</summary>
        public const double LowDiskGiB = 10;

        public static bool DiskIsLow(double? freeGiB) => freeGiB is < LowDiskGiB;

        public static double? FreeDisk(string directory)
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
