using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Tasks;
using Microsoft.Win32;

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
            string qemuRoot = Path.Combine(userProfile, ".local", "share", "reims-ctl", "qemu");
            (string sharedQemu, bool versioned) = SharedQemu(qemuRoot);

            // Sürüm klasörü kullanılıyorsa reims-ctl'e QEMU'nun yeri ayrıca bildirilir.
            ComponentSet wsm = Make(L.T("WSM kurulumu"),
                Path.Combine(localAppData, "Programs", "WSM", "cache", "cargo", "bin"), sharedQemu, versioned);

            ComponentSet source = Make(L.T("reims-vgpu kurulumu"),
                Path.Combine(userProfile, ".cargo", "bin"), sharedQemu, versioned);

            string version = RuntimeInstaller.CurrentDirectory(RuntimeRoot);

            ComponentSet managed = Make(L.T("Pomona paketi"),
                Path.Combine(version, "bin"), Path.Combine(version, "qemu", "bin"), true);

            return wsm.IsComplete ? wsm : source.IsComplete ? source : managed;
        }

        // reims-ctl'in QEMU klasörü: "current" bağlantısı, yoksa adı en yeni sürüm klasörü.
        private static (string Bin, bool Versioned) SharedQemu(string root)
        {
            string current = Path.Combine(root, "current", "bin");

            if (File.Exists(Path.Combine(current, "qemu-system-x86_64.exe")))
                return (current, false);

            try
            {
                string? newest = Directory.Exists(root)
                    ? Directory.GetDirectories(root)
                        .Select(directory => Path.Combine(directory, "bin"))
                        .Where(bin => File.Exists(Path.Combine(bin, "qemu-system-x86_64.exe")))
                        .OrderByDescending(bin => bin, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault()
                    : null;

                return newest != null ? (newest, true) : (current, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (current, false);
            }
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

        /// <summary>
        /// Vulkan kullanılabilir mi? Yükleyici (vulkan-1.dll) tek başına yetmez; bir ekran
        /// sürücüsünün de Vulkan sürücüsünü kaydetmiş olması gerekir.
        /// </summary>
        public static bool VulkanPresent()
        {
            bool loader = File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll"));

            try
            {
                return VulkanUsable(loader, VulkanDrivers());
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                // Kayıt okunamazsa çalışan bir bilgisayarı yanlışlıkla elemeyelim.
                return loader;
            }
        }

        /// <summary>Girdiler kayıt defterindeki sürücü yollarıdır (metin veya metin listesi).</summary>
        public static bool VulkanUsable(bool loader, IEnumerable<object?> drivers) =>
            loader && drivers.Any(entry => entry switch
            {
                string path => !string.IsNullOrWhiteSpace(path),
                string[] paths => paths.Any(path => !string.IsNullOrWhiteSpace(path)),
                _ => false
            });

        // Vulkan yükleyicisinin Windows'ta sürücü aradığı yerler.
        private static IEnumerable<object?> VulkanDrivers()
        {
            // Ekran bağdaştırıcıları ve onlara bağlı yazılım bileşenleri.
            foreach (string deviceClass in new[]
                     {
                         "{4d36e968-e325-11ce-bfc1-08002be10318}",
                         "{5c4c3332-344d-483c-8739-259e934c9cc8}"
                     })
            {
                using RegistryKey? devices = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\" + deviceClass);

                foreach (string id in devices?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    // "Properties" alt anahtarı okunamaz; aygıtlar 0000, 0001, ... diye adlanır.
                    if (!int.TryParse(id, out _))
                        continue;

                    using RegistryKey? device = devices!.OpenSubKey(id);
                    yield return device?.GetValue("VulkanDriverName");
                }
            }

            // Eski kayıt yeri: değer adı sürücü dosyasının yoludur.
            using RegistryKey? legacy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Khronos\Vulkan\Drivers");

            foreach (string path in legacy?.GetValueNames() ?? Array.Empty<string>())
                yield return path;
        }

        [DllImport("WinHvPlatform.dll")]
        private static extern int WHvGetCapability(
            int capabilityCode, out int capabilityBuffer, uint bufferSize, out uint writtenSize);
    }
}
