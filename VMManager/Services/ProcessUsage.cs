using System;
using System.ComponentModel;
using System.Diagnostics;

namespace VMManager.Services
{
    public sealed record ProcessSample(TimeSpan CpuTime, long WorkingSetBytes, DateTime StartTime);

    public static class ProcessUsage
    {
        /// <summary>null: süreç yok veya bilgisi okunamıyor.</summary>
        public static ProcessSample? Read(int pid)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);

                // PID başka bir programa geçmiş olabilir.
                if (!process.ProcessName.StartsWith("qemu", StringComparison.OrdinalIgnoreCase))
                    return null;

                return new ProcessSample(
                    process.TotalProcessorTime, process.WorkingSet64, process.StartTime);
            }
            catch (Exception ex) when (
                ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                return null;
            }
        }
    }
}
