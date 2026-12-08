namespace VMManager.Models
{
    /// <summary>
    /// Yeni makine ayarları. InstallerPath ve MacOsVersion'dan tam olarak biri dolu olur.
    /// </summary>
    public sealed record CreateVmRequest(
        string Name,
        int Cpus,
        int MemoryGiB,
        int DiskGiB,
        string Graphics,
        string Resolution,
        bool Audio,
        bool Network,
        string? InstallerPath,
        string? MacOsVersion,
        bool Offline,
        string? Directory = null);
}
