using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pomona.Services
{
    public sealed record GpuInfo(string Name, bool Integrated);

    /// <summary>Programın çalıştığı bilgisayarın okunan özellikleri.</summary>
    public sealed record HostSpecs(
        string Cpu,
        bool X64,
        bool Avx2,
        int WindowsBuild,
        HostInfo Resources,
        bool Hypervisor,
        bool Vulkan,
        IReadOnlyList<GpuInfo> Gpus,
        IReadOnlyList<string> DoctorProblems);

    public enum Verdict
    {
        Good,
        Warning,
        Problem
    }

    /// <summary>Blocking: kullanıcının düzeltemeyeceği eksik; kurulum sürdürülmez.</summary>
    public sealed record HostFinding(
        Verdict Verdict, string Title, string Value, string Advice, bool Blocking = false);

    /// <summary>Bu bilgisayar için önerilen makine ayarları.</summary>
    public sealed record MachineSuggestion(
        int Cpus, int MemoryGiB, string Resolution, string Graphics);

    public sealed record HostReport(
        Verdict Verdict,
        string Headline,
        string Summary,
        IReadOnlyList<HostFinding> Findings,
        MachineSuggestion Suggestion,
        IReadOnlyList<string> Tips)
    {
        public bool CanInstall => Findings.All(f => !f.Blocking);
    }

    public static class HostProbe
    {
        public static async Task<HostSpecs> ReadAsync(string vmDirectory, Func<Task<string?>>? doctor)
        {
            string? output = doctor == null ? null : await doctor();

            return await Task.Run(() =>
            {
                IReadOnlyList<GpuInfo> gpus = ParseGpus(output);
                bool vulkan = gpus.Count > 0 || HostChecks.VulkanPresent();

                if (gpus.Count == 0)
                    gpus = RegistryGpus();

                return new HostSpecs(
                    CpuName(),
                    RuntimeInformation.OSArchitecture == Architecture.X64,
                    Avx2.IsSupported,
                    Environment.OSVersion.Version.Build,
                    HostResources.Read(vmDirectory),
                    HostChecks.HypervisorPlatformReady(),
                    vulkan,
                    gpus,
                    ParseProblems(output));
            });
        }

        /// <summary>"reims-ctl doctor" çıktısındaki vulkan satırındaki ekran kartları.</summary>
        public static IReadOnlyList<GpuInfo> ParseGpus(string? doctor)
        {
            Match line = Regex.Match(doctor ?? "", @"^ok\s+vulkan:\s*(.+?)\s*$", RegexOptions.Multiline);

            if (!line.Success)
                return Array.Empty<GpuInfo>();

            // Biçim: "Ad (discrete, sürücü.json); Ad (integrated, sürücü.json)"
            return line.Groups[1].Value
                .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(part => Regex.Match(part, @"^(.+) \((\w+), [^)]*\)$"))
                .Where(m => m.Success && m.Groups[2].Value is "discrete" or "integrated")
                .Select(m => new GpuInfo(m.Groups[1].Value, m.Groups[2].Value == "integrated"))
                .ToList();
        }

        /// <summary>Kendi bulgularımızla yinelenmeyen "FAIL" satırları.</summary>
        public static IReadOnlyList<string> ParseProblems(string? doctor) =>
            Regex.Matches(doctor ?? "", @"^FAIL\s+(.+?)\s*$", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value)
                // "checkout" yalnızca "reims-ctl update" komutunu ilgilendirir.
                .Where(text => !text.StartsWith("checkout:", StringComparison.Ordinal) &&
                               !text.StartsWith("hypervisor", StringComparison.Ordinal) &&
                               !text.StartsWith("vulkan:", StringComparison.Ordinal))
                .ToList();

        /// <summary>
        /// Ekran bağdaştırıcılarının adları. Tümleşik/harici ayrımı addan tahmin edilir;
        /// kesin bilgi reims-ctl kurulunca "doctor" çıktısından gelir.
        /// </summary>
        private static IReadOnlyList<GpuInfo> RegistryGpus()
        {
            var found = new List<GpuInfo>();

            try
            {
                using RegistryKey? adapters = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

                foreach (string id in adapters?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    // "Properties" alt anahtarı okunamaz; yalnızca 0000, 0001, ... bağdaştırıcıdır.
                    if (!int.TryParse(id, out _))
                        continue;

                    using RegistryKey? adapter = adapters!.OpenSubKey(id);

                    if (adapter?.GetValue("DriverDesc") is string name &&
                        Regex.IsMatch(name, "NVIDIA|AMD|Radeon|Intel", RegexOptions.IgnoreCase) &&
                        found.All(g => g.Name != name))
                    {
                        bool integrated = Regex.IsMatch(name, @"Intel(?!.*Arc)|Radeon(\(TM\))? Graphics",
                            RegexOptions.IgnoreCase);
                        found.Add(new GpuInfo(name, integrated));
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                // Ad okunamazsa yalnızca Vulkan sürücüsünün varlığı değerlendirilir.
            }

            return found;
        }

        private static string CpuName()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                    @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");

                return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? L.T("Bilinmiyor");
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                return L.T("Bilinmiyor");
            }
        }
    }

    /// <summary>
    /// Özellikleri değerlendirir. reims-vgpu en düşük bellek ve disk değeri bildirmez;
    /// bu sınırlar Pomona'nın önerisidir.
    /// </summary>
    public static class HostAdvisor
    {
        private const int Windows11Build = 22000;

        /// <summary>reims-ctl'in kuralı: işlemcilerin yarısı, en az 2 en çok 8.</summary>
        /// <summary>Hibrit işlemcide hızlı çekirdekleri aşmaz ve ikisini Windows'a bırakır.</summary>
        public static int SuggestCpus(HostInfo host) => host.PerformanceThreads > 0
            ? Math.Min(SuggestCpus(host.LogicalCpus), Math.Max(4, host.PerformanceThreads - 2))
            : SuggestCpus(host.LogicalCpus);

        public static int SuggestCpus(int logicalCpus) =>
            Math.Min(Math.Clamp(logicalCpus / 2, 2, 8), Math.Max(logicalCpus, 1));

        /// <summary>Windows'a da yetecek bellek bırakır.</summary>
        public static int SuggestMemory(double totalGiB) => Math.Round(totalGiB) switch
        {
            <= 0 => 8,
            >= 48 => 16,
            >= 24 => 12,
            >= 16 => 8,
            >= 12 => 6,
            _ => 4
        };

        public static HostReport Assess(HostSpecs specs)
        {
            HostInfo host = specs.Resources;
            double total = Math.Round(host.TotalMemoryGiB);
            bool integratedOnly = specs.Gpus.Count > 0 && specs.Gpus.All(g => g.Integrated);

            var suggestion = new MachineSuggestion(
                SuggestCpus(host),
                SuggestMemory(host.TotalMemoryGiB),
                integratedOnly || total is > 0 and < 16 ? "1600x900" : "1920x1080",
                specs.Vulkan ? "reims-vgpu" : "vmware-svga");

            var findings = new List<HostFinding>
            {
                Windows(specs),
                Processor(specs),
                Hypervisor(specs),
                Graphics(specs),
                Memory(total, host.FreeMemoryGiB),
                Disk(host.FreeDiskGiB)
            };

            findings.AddRange(specs.DoctorProblems.Select(problem => new HostFinding(
                Verdict.Warning, L.T("reims-ctl denetimi"), problem, L.T("reims-ctl doctor bu sorunu bildirdi."))));

            Verdict verdict = findings.Max(f => f.Verdict);

            (string headline, string summary) = verdict switch
            {
                Verdict.Good => (L.T("Bu bilgisayar uygun"),
                    L.T("Sanal makineler için gereken her şey hazır.")),
                Verdict.Warning => (L.T("Çalışır, dikkat edilecek noktalar var"),
                    L.T("Aşağıda sarı işaretli maddeler performansı veya uyumluluğu etkileyebilir.")),
                _ => (L.T("Bu haliyle çalışmaz"),
                    L.T("Aşağıda kırmızı işaretli maddeler çözülmeden macOS makinesi çalıştırılamaz."))
            };

            return new HostReport(verdict, headline, summary, findings, suggestion,
                Tips(specs, suggestion, total));
        }

        private static HostFinding Windows(HostSpecs specs)
        {
            string value = (specs.WindowsBuild >= Windows11Build ? "Windows 11" : L.T("Windows 10 veya eski")) +
                           L.F(" (derleme {0}), ", specs.WindowsBuild) + (specs.X64 ? "x64" : L.T("x64 değil"));

            if (!specs.X64)
                return new(Verdict.Problem, "Windows", value, L.T("macOS makineleri için x86-64 Windows gerekir."), true);

            return specs.WindowsBuild >= Windows11Build
                ? new(Verdict.Good, "Windows", value, "")
                : new(Verdict.Warning, "Windows", value, L.T("reims-vgpu yalnızca Windows 11 üzerinde denendiğini belirtiyor."));
        }

        private static HostFinding Processor(HostSpecs specs)
        {
            string value = L.F("{0} · {1} iş parçacığı", specs.Cpu, specs.Resources.LogicalCpus);

            if (!specs.Avx2)
                return new(Verdict.Problem, L.T("İşlemci"), value, L.T("AVX2 desteği yok. macOS 13 ve sonrası AVX2 ister."), true);

            if (specs.Cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase))
            {
                return new(Verdict.Warning, L.T("İşlemci"), value,
                    L.T("reims-vgpu belgeleri Windows'ta AMD işlemciyle bir deneme bildirmiyor."));
            }

            return specs.Resources.LogicalCpus < 4
                ? new(Verdict.Warning, L.T("İşlemci"), value, L.T("4'ten az iş parçacığı: macOS çok yavaş çalışır."))
                : new(Verdict.Good, L.T("İşlemci"), value, "");
        }

        private static HostFinding Hypervisor(HostSpecs specs) => specs.Hypervisor
            ? new(Verdict.Good, L.T("Sanallaştırma"), L.T("Windows Hypervisor Platform açık"), "")
            : new(Verdict.Problem, L.T("Sanallaştırma"), L.T("Windows Hypervisor Platform kapalı"),
                L.T("\"Windows özelliklerini aç veya kapat\" bölümünden açıp bilgisayarı yeniden başlatın. Açılamıyorsa BIOS'ta sanallaştırmayı etkinleştirin."));

        private static HostFinding Graphics(HostSpecs specs)
        {
            if (!specs.Vulkan)
            {
                return new(Verdict.Warning, L.T("Ekran kartı"), L.T("Vulkan sürücüsü bulunamadı"),
                    L.T("Ekran kartı sürücüsünü güncelleyin. O zamana kadar grafik olarak vmware-svga seçilebilir (3B hızlandırma olmaz)."));
            }

            if (specs.Gpus.Count == 0)
                return new(Verdict.Good, L.T("Ekran kartı"), L.T("Vulkan sürücüsü kurulu"), "");

            string value = string.Join(" + ", specs.Gpus.Select(g =>
                g.Name + (g.Integrated ? L.T(" (tümleşik)") : L.T(" (harici)"))));

            if (specs.Gpus.Any(g => Regex.IsMatch(g.Name, @"GTX 10[5-8]0")))
            {
                return new(Verdict.Warning, L.T("Ekran kartı"), value,
                    L.T("GTX 10 serisinde makine penceresinin açılışta donduğu bildirilmiş."));
            }

            return specs.Gpus.All(g => g.Integrated)
                ? new(Verdict.Warning, L.T("Ekran kartı"), value,
                    L.T("Yalnızca tümleşik ekran kartı: görüntü için ek bellek kopyalanır, daha yavaş olabilir."))
                : new(Verdict.Good, L.T("Ekran kartı"), value, "");
        }

        private static HostFinding Memory(double total, double free)
        {
            string value = total <= 0
                ? L.T("Okunamadı")
                : L.F("{0:0} GB (şu an boş {1:0.#} GB)", total, free);

            return total switch
            {
                <= 0 => new(Verdict.Warning, L.T("Bellek"), value, ""),
                < 8 => new(Verdict.Problem, L.T("Bellek"), value, L.T("macOS ve Windows'u birlikte çalıştırmaya yetmez."), true),
                < 16 => new(Verdict.Warning, L.T("Bellek"), value, L.T("16 GB altı: makine çalışırken diğer programları kapatın.")),
                _ => new(Verdict.Good, L.T("Bellek"), value, "")
            };
        }

        private static HostFinding Disk(double? free)
        {
            if (free is not double gib)
                return new(Verdict.Warning, L.T("Boş disk alanı"), L.T("Okunamadı"), "");

            string value = L.F("{0:0} GB (makine klasörünün sürücüsünde)", gib);

            return gib switch
            {
                < 40 => new(Verdict.Problem, L.T("Boş disk alanı"), value, L.T("macOS kurulumu için en az 40 GB boşaltın.")),
                < 100 => new(Verdict.Warning, L.T("Boş disk alanı"), value,
                    L.T("Sanal disk kullandıkça büyür; yer biterse makine duraklar.")),
                _ => new(Verdict.Good, L.T("Boş disk alanı"), value, "")
            };
        }

        private static IReadOnlyList<string> Tips(HostSpecs specs, MachineSuggestion suggestion, double total)
        {
            var tips = new List<string>();

            if (total >= suggestion.MemoryGiB + 4)
            {
                int together = Math.Max(1, (int)((total - 8) / suggestion.MemoryGiB));
                tips.Add(L.F("Önerilen ayarlarla aynı anda en fazla {0} makine çalıştırın.", together));
            }

            if (specs.Resources.FreeMemoryGiB > 0 && specs.Resources.FreeMemoryGiB < suggestion.MemoryGiB)
                tips.Add(L.T("Şu an boş bellek önerilen değerden az: başlatmadan önce programları veya diğer makineleri kapatın."));

            if (specs.Gpus.Any(g => g.Integrated) && specs.Gpus.Any(g => !g.Integrated))
            {
                tips.Add(L.T("İki ekran kartı var; makine varsayılan olarak harici kartı kullanır. Ekran diğer karta bağlıysa her kare kopyalanır."));
            }

            tips.Add(L.T("Sanal diski SSD üzerinde tutun."));
            tips.Add(L.T("Kurulum bittikten sonra installer'ı makinenin Yönetim sekmesinden çıkarın."));

            return tips;
        }
    }
}
