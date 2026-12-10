using System;
using System.IO;

namespace Pomona.Services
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

        /// <summary>
        /// Programın ayar, günlük ve bileşen klasörü. Program eski adıyla (VMManager)
        /// kullanılmışsa o klasör taşınmadan kullanılmaya devam eder.
        /// </summary>
        public static string DataFolder(string localAppData)
        {
            string current = Path.Combine(localAppData, "Pomona");
            string previous = Path.Combine(localAppData, "VMManager");

            return !Directory.Exists(current) && Directory.Exists(previous) ? previous : current;
        }

        public static string ScanLocationsFile =>
            Path.Combine(DataFolder(LocalAppData), "scan-locations.txt");

        public static string MacVersionsFile =>
            Path.Combine(DataFolder(LocalAppData), "mac-versions.txt");

        public static string BackupsFile =>
            Path.Combine(DataFolder(LocalAppData), "backups.txt");

        public static string PerformanceFile =>
            Path.Combine(DataFolder(LocalAppData), "performance.json");

        public static string SettingsFile =>
            Path.Combine(DataFolder(LocalAppData), "settings.json");

        public static string LogFile =>
            Path.Combine(DataFolder(LocalAppData), "logs", "app.log");

        public static string ReimsCtl => ComponentLocator.CreateDefault().Find().ReimsCtl;

        private static string ReimsData =>
            Path.Combine(UserProfile, ".local", "share", "reims-ctl");

        /// <summary>reims-ctl'in yeni makineleri oluşturduğu varsayılan klasör.</summary>
        public static string VmDirectory => Path.Combine(ReimsData, "vms");

        public static string QemuImg => ComponentLocator.CreateDefault().Find().QemuImg;

        public static string[] InstallerDirectories => new[]
        {
            Path.Combine(WsmDirectory, "runtime", "reims-ctl", "installers"),
            Path.Combine(ReimsData, "installers")
        };

        public static string[] DefaultScanLocations => new[]
        {
            Path.Combine(WsmDirectory, "runtime", "reims-ctl", "vms"),
            VmDirectory
        };
    }
}
