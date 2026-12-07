using System;
using System.IO;

namespace VMManager.Services
{
    /// <summary>
    /// Varsayılan yollar tek yerde. Ayarlar ekranı geldiğinde buradan yönetilecek.
    /// </summary>
    public static class AppPaths
    {
        private static string LocalAppData =>
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        private static string UserProfile =>
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        private static string WsmDirectory =>
            Path.Combine(LocalAppData, "Programs", "WSM");

        public static string ScanLocationsFile =>
            Path.Combine(LocalAppData, "VMManager", "scan-locations.txt");

        public static string ReimsCtl =>
            Path.Combine(WsmDirectory, "cache", "cargo", "bin", "reims-ctl.exe");

        public static string[] DefaultScanLocations => new[]
        {
            Path.Combine(WsmDirectory, "runtime", "reims-ctl", "vms"),
            Path.Combine(UserProfile, ".local", "share", "reims-ctl", "vms")
        };
    }
}
