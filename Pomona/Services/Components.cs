using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Pomona.Services
{
    /// <summary>Birlikte çalışan bir reims-ctl + reims-util + QEMU takımı.</summary>
    public record ComponentSet(
        string Source,
        string ReimsCtl,
        string ReimsUtil,
        string QemuSystem,
        string QemuImg,
        bool Managed)
    {
        public bool HasReimsCtl => File.Exists(ReimsCtl);
        public bool HasReimsUtil => File.Exists(ReimsUtil);
        public bool HasQemu => File.Exists(QemuSystem);
        public bool IsComplete => HasReimsCtl && HasReimsUtil && HasQemu;
    }

    /// <summary>
    /// Kurulu bileşenleri arar. Önce kullanıcının mevcut kurulumları (WSM, kaynaktan
    /// kurulum), sonra bu programın kendi indirdiği paket.
    /// </summary>
    public class ComponentLocator
    {
        private readonly string localAppData;
        private readonly string userProfile;

        public ComponentLocator(string localAppData, string userProfile)
        {
            this.localAppData = localAppData;
            this.userProfile = userProfile;
        }

        public static ComponentLocator CreateDefault() => new(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        /// <summary>Programın indirdiği paketlerin klasörü.</summary>
        public string RuntimeRoot => Path.Combine(AppPaths.DataFolder(localAppData), "runtime");

        /// <summary>Kullanılacak takım. Hiçbiri tam değilse eksikleri gösteren programın kendi takımı.</summary>
        public ComponentSet Find(AppSettings settings)
        {
            ComponentSet set = Find();

            // Elle verilen yol artık yoksa otomatik bulunan kullanılır.
            if (File.Exists(settings.ReimsCtlPath))
            {
                string util = Path.Combine(Path.GetDirectoryName(settings.ReimsCtlPath)!, "reims-util.exe");

                set = set with
                {
                    Source = L.T("Ayarlardaki yol"),
                    ReimsCtl = settings.ReimsCtlPath,
                    ReimsUtil = File.Exists(util) ? util : set.ReimsUtil
                };
            }

            if (File.Exists(settings.QemuPath))
            {
                set = set with
                {
                    QemuSystem = settings.QemuPath,
                    QemuImg = Path.Combine(Path.GetDirectoryName(settings.QemuPath)!, "qemu-img.exe"),
                    // reims-ctl'e bu QEMU'nun bildirilmesi gerekir.
                    Managed = true
                };
            }

            return set;
        }

        public ComponentSet Find()
        {
            string sharedQemu = Path.Combine(userProfile, ".local", "share", "reims-ctl", "qemu", "current", "bin");

            ComponentSet wsm = Make(L.T("WSM kurulumu"),
                Path.Combine(localAppData, "Programs", "WSM", "cache", "cargo", "bin"), sharedQemu, false);

            ComponentSet source = Make(L.T("reims-vgpu kurulumu"),
                Path.Combine(userProfile, ".cargo", "bin"), sharedQemu, false);

            string version = RuntimeInstaller.CurrentDirectory(RuntimeRoot);

            ComponentSet managed = Make(L.T("Pomona paketi"),
                Path.Combine(version, "bin"), Path.Combine(version, "qemu", "bin"), true);

            return wsm.IsComplete ? wsm : source.IsComplete ? source : managed;
        }

        private static ComponentSet Make(string source, string ctlDirectory, string qemuDirectory, bool managed) =>
            new(source,
                Path.Combine(ctlDirectory, "reims-ctl.exe"),
                Path.Combine(ctlDirectory, "reims-util.exe"),
                Path.Combine(qemuDirectory, "qemu-system-x86_64.exe"),
                Path.Combine(qemuDirectory, "qemu-img.exe"),
                managed);
    }

    /// <summary>Windows tarafındaki gereksinimler.</summary>
    public static class HostChecks
    {
        /// <summary>Windows Hypervisor Platform açık ve hipervizör çalışıyor mu? Yönetici hakkı gerektirmez.</summary>
        public static bool HypervisorPlatformReady()
        {
            try
            {
                // 0 = WHvCapabilityCodeHypervisorPresent
                int result = WHvGetCapability(0, out int present, sizeof(int), out _);
                return result >= 0 && present != 0;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }

        /// <summary>
        /// Windows Hypervisor Platform özelliğini açar (yönetici izni ister). dism çıkış
        /// kodunu döndürür; izin reddedilirse Win32Exception fırlatır.
        /// </summary>
        public static async Task<int> EnableHypervisorPlatformAsync()
        {
            using Process process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "dism.exe"),
                Arguments = "/online /enable-feature /featurename:HypervisorPlatform /all /norestart",
                UseShellExecute = true,
                Verb = "runas"
            }) ?? throw new InvalidOperationException(L.T("dism başlatılamadı."));

            await process.WaitForExitAsync();
            return process.ExitCode;
        }

        /// <summary>Ekran kartı sürücüsünün Vulkan yükleyicisi kurulu mu?</summary>
        public static bool VulkanPresent() =>
            File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll"));

        [DllImport("WinHvPlatform.dll")]
        private static extern int WHvGetCapability(
            int capabilityCode, out int capabilityBuffer, uint bufferSize, out uint writtenSize);
    }
}
