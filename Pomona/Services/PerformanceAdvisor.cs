using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Pomona.Models;

namespace Pomona.Services
{
    /// <summary>Takılmayı etkileyen ana makine bilgileri. RefreshHz 0 ise okunamamıştır.</summary>
    public sealed record PerfHost(HostInfo Resources, int RefreshHz, bool OnBattery)
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr dc, int index);

        public static PerfHost Read(string vmDirectory)
        {
            const int verticalRefresh = 116;
            IntPtr dc = GetDC(IntPtr.Zero);
            int hertz = GetDeviceCaps(dc, verticalRefresh);
            ReleaseDC(IntPtr.Zero, dc);

            return new PerfHost(
                HostResources.Read(vmDirectory),
                hertz > 1 ? hertz : 0,
                SystemParameters.PowerLineStatus == PowerLineStatus.Offline);
        }
    }

    public enum PerfFix
    {
        None,
        UseNvme,
        UseSata,
        Cpus,
        Memory,
        DisplaySettings
    }

    /// <summary>Value: Cpus için vCPU sayısı, Memory için MiB.</summary>
    public sealed record PerfTip(string Title, string Text, PerfFix Fix = PerfFix.None, int Value = 0)
    {
        public bool HasAction => Fix != PerfFix.None;

        public string Action => Fix switch
        {
            PerfFix.UseNvme => L.T("NVMe'ye Geçir"),
            PerfFix.UseSata => L.T("SATA'ya Dön"),
            PerfFix.Cpus => L.F("{0} vCPU Yap", Value),
            PerfFix.Memory => L.F("{0} GB Yap", Value / 1024),
            PerfFix.DisplaySettings => L.T("Ekran Ayarlarını Aç"),
            _ => ""
        };
    }

    /// <summary>
    /// Makine ayarlarına ve bilgisayara bakıp takılmayı azaltabilecek adımları sıralar.
    /// Hiçbir şeyi kendiliğinden değiştirmez.
    /// </summary>
    public static class PerformanceAdvisor
    {
        // Anahtar yoksa reims-ctl diski SATA (AHCI) bağlar.
        public static string DiskController(VirtualMachine vm) =>
            vm.Settings.GetValueOrDefault("q35.disk_controller", "ahci");

        public static IReadOnlyList<PerfTip> Assess(VirtualMachine vm, PerfHost host)
        {
            var tips = new List<PerfTip>();

            if (!vm.HasConfig || vm.Guest != null)
                return tips;

            string controller = DiskController(vm);

            if (controller == "ahci" && vm.Profile.StartsWith("q35", StringComparison.Ordinal))
            {
                string text = L.T("Sistem diski SATA olarak bağlı. reims-vgpu ölçümlerinde NVMe küçük okumalarda 1,7–2,9, yazmalarda 2,9–3,7 kat hızlı.");

                if (vm.Installer.Length > 0)
                    text += " " + L.T("Geçmeden önce installer'ı çıkarın (macOS kurulduysa).");

                tips.Add(new(L.T("Disk bağlantısı"), text, PerfFix.UseNvme));
            }
            else if (controller == "nvme")
            {
                tips.Add(new(L.T("Disk bağlantısı"),
                    L.T("Disk NVMe olarak bağlı. Makine açılmazsa SATA'ya dönebilirsiniz."), PerfFix.UseSata));
            }

            if (vm.Graphics == "vmware-svga")
            {
                tips.Add(new(L.T("Grafik"),
                    L.T("vmware-svga'da 3D hızlandırma yoktur; arayüz yavaş kalır. Yönetim sekmesinden reims-vgpu seçin.")));
            }

            if (host.RefreshHz > 0 && host.RefreshHz % 60 is > 1 and < 59)
            {
                tips.Add(new(L.T("Ekran yenileme hızı"),
                    L.F("Ekranınız {0} Hz, sanal ekran ise genellikle 60 Hz çalışır. Hızlar birbirine bölünmeyince kaydırma ve animasyonlar takılıyor gibi görünür. Makineyi kullanırken ekranı 60 Hz yapıp deneyin.", host.RefreshHz),
                    PerfFix.DisplaySettings));
            }

            int cpus = HostAdvisor.SuggestCpus(host.Resources);

            if (vm.CPUs > cpus)
            {
                string text = host.Resources.PerformanceThreads > 0
                    ? L.F("Makinede {0} vCPU var; işlemcinizin hızlı çekirdekleri {1} iş parçacığı sunuyor. Fazlası yavaş çekirdeklere düşer ve Windows'a yer kalmaz. {2} vCPU deneyin.",
                        vm.CPUs, host.Resources.PerformanceThreads, cpus)
                    : L.F("Makinede {0} vCPU var, bilgisayarınızda {1} iş parçacığı. Windows'a yer bırakmak için {2} vCPU deneyin.",
                        vm.CPUs, host.Resources.LogicalCpus, cpus);

                tips.Add(new(L.T("İşlemci"), text, PerfFix.Cpus, cpus));
            }

            double total = host.Resources.TotalMemoryGiB;
            int memory = HostAdvisor.SuggestMemory(total);

            // Bilgisayarın yarısı veya fazlası: Windows makinenin belleğini diske atabilir.
            if (total > 0 && vm.MemoryMiB / 1024.0 >= total / 2 - 0.5 && vm.MemoryMiB > memory * 1024)
            {
                tips.Add(new(L.T("Bellek"),
                    L.F("Makineye {0} GB verilmiş (bilgisayarda {1:0} GB) ve grafik belleği buna eklenir. Windows sıkışıp makinenin belleğini diske atarsa takılma olur. {2} GB deneyin.",
                        vm.MemoryMiB / 1024, total, memory),
                    PerfFix.Memory, memory * 1024));
            }

            if (host.OnBattery)
            {
                tips.Add(new(L.T("Güç"),
                    L.T("Bilgisayar pilde çalışıyor; işlemci ve ekran kartı yavaşlatılır. Adaptörü takın.")));
            }

            return tips;
        }
    }
}
