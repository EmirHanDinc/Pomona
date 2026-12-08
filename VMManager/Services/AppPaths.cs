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

        public static string SettingsFile =>
            Path.Combine(LocalAppData, "VMManager", "settings.json");

        public static string LogFile =>
            Path.Combine(LocalAppData, "VMManager", "logs", "app.log");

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
