using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using Pomona.Models;

namespace Pomona.Services
{
    /// <summary>
    /// Çalışan makineden tek ölçüm. HostIdle/HostTotal Windows açıldığından beri geçen
    /// işlemci zamanıdır; anlamlı olan iki ölçüm arasındaki farktır.
    /// </summary>
    public sealed record PerfSample(
        TimeSpan Uptime, TimeSpan CpuTime, double FreeMemoryGiB,
        long HostIdle, long HostTotal, bool OnBattery)
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        /// <summary>null: süreç yok veya okunamıyor.</summary>
        public static PerfSample? Read(int pid, string vmDirectory)
        {
            if (ProcessUsage.Read(pid) is not ProcessSample process ||
                !GetSystemTimes(out long idle, out long kernel, out long user))
            {
                return null;
            }

            // Çekirdek zamanı boş zamanı da içerir.
            return new PerfSample(
                DateTime.Now - process.StartTime, process.CpuTime,
                HostResources.Read(vmDirectory).FreeMemoryGiB,
                idle, kernel + user,
                SystemParameters.PowerLineStatus == PowerLineStatus.Offline);
        }
    }

    /// <summary>reims-vgpu'nun makine günlüğüne yazdığı, oturum başından beri biriken sayaçlar.</summary>
    public sealed record GraphicsCounters(long Frames, long DroppedRefreshes, long SlowPipelines)
    {
        /// <summary>null: günlükte bu sayaçlar henüz yok.</summary>
        public static GraphicsCounters? Parse(IEnumerable<string> lines)
        {
            string[] counts = lines
                .Where(l => l.StartsWith("reims-vgpu: degradation counts:", StringComparison.Ordinal))
                .ToArray();

            // Satır her sayacı içermeyebilir: her birinin son görülen değeri alınır.
            long? Count(string name)
            {
                var pattern = new Regex($@"(?<![\w-]){name} (\d+)");
                Match? found = counts.Reverse().Select(l => pattern.Match(l)).FirstOrDefault(m => m.Success);

                return found != null && long.TryParse(found.Groups[1].Value, out long value) ? value : null;
            }

            long? frames = Count("rt-presents");

            return frames == null
                ? null
                : new GraphicsCounters(
                    frames.Value, Count("vblank-dropped") ?? 0, Count("pipeline-create-replies-over-16ms") ?? 0);
        }

        public static GraphicsCounters? Read(string vmFolder)
        {
            string path = Path.Combine(vmFolder, "logs", "qemu.log");

            try
            {
                if (!File.Exists(path))
                    return null;

                using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);

                return Parse(reader.ReadToEnd().Split('\n'));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Bir çalışma oturumunun özeti. Paylar 0..1 arasıdır.</summary>
    public sealed record PerfReport(
        DateTime Started,
        int Minutes,
        int Cpus,
        int MemoryMiB,
        string DiskController,
        double CoresUsed,
        double CoresPeak,
        double HostBusy,
        double HostSaturatedShare,
        double FreeMemoryGiB,
        double LowMemoryShare,
        double BatteryShare,
        GraphicsCounters? Graphics);

    /// <summary>Süren oturumun ölçümlerini biriktirir.</summary>
    public sealed class PerfSession
    {
        /// <summary>Açılış yükü sonucu bozmasın diye ilk dakikalar sayılmaz.</summary>
        public static readonly TimeSpan Warmup = TimeSpan.FromMinutes(2);

        /// <summary>Bundan kısa ölçümden rapor çıkarılmaz.</summary>
        public static readonly TimeSpan Minimum = TimeSpan.FromMinutes(3);

        private readonly List<double> cores = new();
        private readonly List<double> busy = new();
        private readonly List<double> free = new();
        private PerfSample? previous;
        private int battery;

        public PerfSession(int pid, VirtualMachine vm, DateTime started)
        {
            Pid = pid;
            Folder = vm.FolderPath;
            Cpus = vm.CPUs;
            MemoryMiB = vm.MemoryMiB;
            DiskController = PerformanceAdvisor.DiskController(vm);
            Started = started;
        }

        public int Pid { get; }
        public string Folder { get; }
        public DateTime Started { get; }
        public int Cpus { get; }
        public int MemoryMiB { get; }
        public string DiskController { get; }
        public TimeSpan Measured { get; private set; }

        public void Add(PerfSample sample)
        {
            if (sample.Uptime < Warmup)
                return;

            TimeSpan elapsed = previous == null ? TimeSpan.Zero : sample.Uptime - previous.Uptime;

            // Çok sık ölçüm yanıltır; sıradaki ölçüm aynı başlangıçtan hesaplanır.
            if (previous != null && elapsed < TimeSpan.FromSeconds(3))
                return;

            // Uzun boşluk (uyku, kapalı kalma) ölçüme katılmaz.
            if (previous != null && elapsed <= TimeSpan.FromMinutes(1))
            {
                Measured += elapsed;
                cores.Add(Math.Max(0, (sample.CpuTime - previous.CpuTime) / elapsed));

                long total = sample.HostTotal - previous.HostTotal;

                if (total > 0)
                    busy.Add(Math.Clamp(1 - (double)(sample.HostIdle - previous.HostIdle) / total, 0, 1));

                free.Add(sample.FreeMemoryGiB);

                if (sample.OnBattery)
                    battery++;
            }

            previous = sample;
        }

        /// <summary>null: henüz yeterli ölçüm yok.</summary>
        public PerfReport? Build(GraphicsCounters? graphics)
        {
            if (Measured < Minimum || cores.Count == 0)
                return null;

            double[] sorted = cores.Order().ToArray();

            return new PerfReport(
                Started, (int)Math.Round(Measured.TotalMinutes), Cpus, MemoryMiB, DiskController,
                cores.Average(),
                sorted[(int)(0.95 * (sorted.Length - 1))],
                busy.Count > 0 ? busy.Average() : 0,
                Share(busy, b => b > 0.85),
                free.Average(),
                Share(free, f => f < 2),
                (double)battery / free.Count,
                graphics);
        }

        private static double Share(List<double> values, Func<double, bool> match) =>
            values.Count == 0 ? 0 : (double)values.Count(match) / values.Count;
    }

    /// <summary>Rapora dayanan ayar değişikliği. Değerler: Cpus için vCPU, Memory için MiB.</summary>
    public sealed record PerfChange(PerfFix Fix, int From, int To, string Reason)
    {
        public string Title => Fix switch
        {
            PerfFix.Cpus => L.F("İşlemci: {0} → {1} vCPU", From, To),
            PerfFix.Memory => L.F("Bellek: {0} → {1} GB", From / 1024, To / 1024),
            _ => L.T("Disk bağlantısı: SATA → NVMe")
        };

        /// <summary>Makinenin açılışını etkilemez; onaysız da uygulanabilir.</summary>
        public bool Safe => Fix is PerfFix.Cpus or PerfFix.Memory;
    }

    public static class PerformanceAnalyzer
    {
        /// <summary>Makine ölçüm boyunca neredeyse hiç iş yapmadı.</summary>
        private static bool Idle(PerfReport report) => report.CoresPeak < 2;

        /// <summary>Raporun gösterdiği sorunlara karşı uygulanabilecek değişiklikler.</summary>
        public static IReadOnlyList<PerfChange> Changes(PerfReport report, VirtualMachine vm, HostInfo host)
        {
            var changes = new List<PerfChange>();

            // Ayarlar ölçümden sonra değiştiyse o ölçüm artık yol göstermez.
            if (!vm.HasConfig || vm.Guest != null || vm.CPUs != report.Cpus || vm.MemoryMiB != report.MemoryMiB)
                return changes;

            int cpus = HostAdvisor.SuggestCpus(host);

            // Boşta geçen ölçüm kaç çekirdek gerektiğini göstermez.
            bool used = !Idle(report);

            if (used && vm.CPUs > cpus && (report.HostSaturatedShare >= 0.15 || report.CoresPeak <= cpus))
            {
                changes.Add(new(PerfFix.Cpus, vm.CPUs, cpus,
                    report.HostSaturatedShare >= 0.15
                        ? L.F("Bilgisayarın işlemcisi ölçüm süresinin %{0:0} kadarında doluydu.", report.HostSaturatedShare * 100)
                        : L.F("Makine en yoğun anında {0:0.#} çekirdek kullandı; fazlası boşuna yer tutuyor.", report.CoresPeak)));
            }
            else if (used && vm.CPUs < cpus && report.CoresPeak >= vm.CPUs * 0.85 && report.HostSaturatedShare < 0.1)
            {
                changes.Add(new(PerfFix.Cpus, vm.CPUs, cpus,
                    L.T("Makine çekirdeklerinin neredeyse tamamını kullandı ve bilgisayarda boş işlemci vardı.")));
            }

            if (report.LowMemoryShare >= 0.2 && vm.MemoryMiB > 8 * 1024)
            {
                changes.Add(new(PerfFix.Memory, vm.MemoryMiB, Math.Max(8 * 1024, vm.MemoryMiB - 4 * 1024),
                    L.F("Ölçüm süresinin %{0:0} kadarında Windows'ta 2 GB'tan az boş bellek kaldı.", report.LowMemoryShare * 100)));
            }

            if (PerformanceAdvisor.DiskController(vm) == "ahci" && vm.Installer.Length == 0 &&
                vm.Profile.StartsWith("q35", StringComparison.Ordinal))
            {
                changes.Add(new(PerfFix.UseNvme, 0, 0,
                    L.T("Disk SATA olarak bağlı; NVMe okuma ve yazmada daha hızlıdır.")));
            }

            return changes;
        }

        /// <summary>Raporda görülen ama Pomona'nın değiştirmediği şeyler.</summary>
        public static IReadOnlyList<string> Findings(PerfReport report, PerfHost host)
        {
            var findings = new List<string>();

            if (Idle(report))
                findings.Add(L.T("Makine ölçüm boyunca neredeyse boştaydı; işlemci ayarı için karar verilmedi. Takılmayı gördüğünüz işleri yaparak yeniden ölçün."));

            if (report.Graphics is { DroppedRefreshes: > 1000 } graphics)
            {
                findings.Add(L.F("macOS {0} ekran yenilemesini zamanında karşılayamadı. Makine boşta veya ekranı uykudayken de artabilir.", graphics.DroppedRefreshes));
            }

            if (report.Graphics is { SlowPipelines: > 100 })
            {
                findings.Add(L.T("İlk kez çizilen efektler için gölgelendirici hazırlanırken beklemeler oldu. Bunlar tekrar kullanımda genellikle azalır."));
            }

            if (report.BatteryShare >= 0.2)
                findings.Add(L.T("Ölçümün bir bölümü pilde geçti; adaptör takılıyken yeniden deneyin."));

            if (host.RefreshHz > 0 && host.RefreshHz % 60 is > 1 and < 59)
                findings.Add(L.F("Ekran {0} Hz; Windows ekran ayarlarından 60 Hz deneyin.", host.RefreshHz));

            return findings;
        }
    }

    /// <summary>Uygulanan değişiklikten önceki değerler.</summary>
    public sealed record PerfUndo(int Cpus, int MemoryMiB, string DiskController);

    public sealed class PerfRecord
    {
        public PerfReport? Last { get; set; }
        public PerfReport? Previous { get; set; }
        public PerfUndo? Undo { get; set; }
        public bool AutoApply { get; set; }
    }

    /// <summary>
    /// Raporlar Pomona'nın kendi klasöründe saklanır; makine klasörüne bir şey yazılmaz.
    /// file null ise yalnızca bellekte tutulur.
    /// </summary>
    public class PerformanceStore
    {
        private readonly string? file;
        private readonly Dictionary<string, PerfRecord> records = new(StringComparer.OrdinalIgnoreCase);

        public PerformanceStore(string? file = null)
        {
            this.file = file;

            try
            {
                if (file != null && File.Exists(file) &&
                    JsonSerializer.Deserialize<Dictionary<string, PerfRecord>>(File.ReadAllText(file)) is { } saved)
                {
                    foreach ((string folder, PerfRecord record) in saved)
                        records[folder] = record;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Raporlar yalnızca bilgi amaçlıdır; sonraki oturumda yeniden oluşur.
            }
        }

        public PerfRecord For(string folder) =>
            records.TryGetValue(folder, out PerfRecord? record) ? record : records[folder] = new PerfRecord();

        /// <returns>Bu makinenin ilk raporuysa true.</returns>
        public bool Add(string folder, PerfReport report)
        {
            PerfRecord record = For(folder);
            bool first = record.Last == null;

            // Aynı oturumun yeni raporu eskisinin yerine geçer.
            if (record.Last != null && (record.Last.Started - report.Started).Duration() > TimeSpan.FromSeconds(10))
                record.Previous = record.Last;

            record.Last = report;
            Save();
            return first;
        }

        /// <summary>Aynı klasörde yeni makine oluşturulursa eski raporlar unutulur.</summary>
        public void Forget(string folder)
        {
            if (records.Remove(folder))
                Save();
        }

        public void Save()
        {
            if (file == null)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, JsonSerializer.Serialize(records));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Çalışan makinelerin oturumlarını izler. Yalnızca Pomona açıkken ölçer.</summary>
    public class PerformanceMonitor
    {
        private readonly Func<int, PerfSample?> sample;
        private readonly PerformanceStore store;
        private readonly Dictionary<string, PerfSession> sessions = new(StringComparer.OrdinalIgnoreCase);

        public PerformanceMonitor(Func<int, PerfSample?> sample, PerformanceStore store)
        {
            this.sample = sample;
            this.store = store;
        }

        public void Running(VirtualMachine vm, int pid)
        {
            if (sample(pid) is not PerfSample current)
                return;

            if (!sessions.TryGetValue(vm.FolderPath, out PerfSession? session) || session.Pid != pid)
                sessions[vm.FolderPath] = session = new PerfSession(pid, vm, DateTime.Now - current.Uptime);

            session.Add(current);
        }

        /// <summary>Süren oturum için rapor çıkarır; oturum devam eder.</summary>
        public PerfReport? Report(string folder)
        {
            if (!sessions.TryGetValue(folder, out PerfSession? session) ||
                session.Build(GraphicsCounters.Read(folder)) is not PerfReport report)
            {
                return null;
            }

            store.Add(folder, report);
            return report;
        }

        public TimeSpan? Measured(string folder) =>
            sessions.TryGetValue(folder, out PerfSession? session) ? session.Measured : null;

        /// <summary>Makine durdu. Rapor çıktıysa ve ilkiyse First true olur.</summary>
        public (PerfReport? Report, bool First) Stopped(string folder)
        {
            if (!sessions.Remove(folder, out PerfSession? session) ||
                session.Build(GraphicsCounters.Read(folder)) is not PerfReport report)
            {
                return (null, false);
            }

            return (report, store.Add(folder, report));
        }

        /// <summary>Pomona kapanırken süren oturumların raporunu saklar.</summary>
        public void SaveAll()
        {
            foreach (string folder in sessions.Keys.ToArray())
                Report(folder);
        }
    }
}
