using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Pomona.Models;
using Pomona.Services;

namespace Pomona.ViewModels
{
    // PERFORMANS sekmesi: ölçüm raporu ve rapora dayalı optimizasyon
    public partial class ManageViewModel
    {
        private IReadOnlyList<PerfRow> reportRows = Array.Empty<PerfRow>();
        private IReadOnlyList<PerfChange> changes = Array.Empty<PerfChange>();
        private IReadOnlyList<string> findings = Array.Empty<string>();
        private string reportTitle = "";
        private string changeNote = "";
        private string measurement = "";
        private bool showPerformanceTab;

        public PerformanceStore Reports { get; private set; } = null!;

        /// <summary>null: ölçüm yapılmıyor.</summary>
        public PerformanceMonitor? Monitor { get; set; }

        public RelayCommand OptimizeCommand { get; private set; } = null!;
        public RelayCommand UndoCommand { get; private set; } = null!;
        public RelayCommand ReportNowCommand { get; private set; } = null!;

        public IReadOnlyList<PerfRow> ReportRows
        {
            get => reportRows;
            private set => Set(ref reportRows, value);
        }

        public IReadOnlyList<PerfChange> Changes
        {
            get => changes;
            private set => Set(ref changes, value);
        }

        public IReadOnlyList<string> Findings
        {
            get => findings;
            private set => Set(ref findings, value);
        }

        public string ReportTitle
        {
            get => reportTitle;
            private set => Set(ref reportTitle, value);
        }

        public string ChangeNote
        {
            get => changeNote;
            private set => Set(ref changeNote, value);
        }

        /// <summary>Süren ölçümün durumu veya raporun nasıl oluşacağı.</summary>
        public string Measurement
        {
            get => measurement;
            private set => Set(ref measurement, value);
        }

        public bool HasReport => ReportRows.Count > 0;
        public bool HasPrevious => Record?.Previous != null;
        public bool HasChanges => Changes.Count > 0;
        public bool CanUndo => Record?.Undo != null;

        public bool ShowPerformanceTab
        {
            get => showPerformanceTab;
            set => Set(ref showPerformanceTab, value);
        }

        public bool AutoApply
        {
            get => Record?.AutoApply == true;
            set
            {
                if (machine == null || value == AutoApply)
                    return;

                if (!value || confirm(L.F("\"{0}\" kapandığında rapora göre işlemci ve bellek ayarı onay sorulmadan değiştirilsin mi?\n\nDisk ve diğer ayarlara dokunulmaz. Her değişiklik günlüğe yazılır ve geri alınabilir.", machine.Name)))
                {
                    Record!.AutoApply = value;
                    Reports.Save();
                }

                OnPropertyChanged();
            }
        }

        private PerfRecord? Record => machine == null ? null : Reports.For(machine.FolderPath);

        private void InitializeReport(ManageOptions options)
        {
            Reports = options.Reports ?? new PerformanceStore();

            OptimizeCommand = Command(
                () => OptimizeAsync(machine!, Changes, ask: true),
                () => CanModify && HasChanges);
            UndoCommand = Command(UndoAsync, () => CanModify && CanUndo);
            ReportNowCommand = new RelayCommand(
                _ =>
                {
                    if (Monitor?.Report(machine!.FolderPath) != null)
                        RefreshReport();
                },
                _ => machine != null && Monitor?.Measured(machine.FolderPath) >= PerfSession.Minimum);
        }

        public void RefreshMeasurement()
        {
            TimeSpan? measured = machine == null ? null : Monitor?.Measured(machine.FolderPath);

            Measurement = measured switch
            {
                null => L.T("Rapor, Pomona açıkken makineyi en az 5 dakika kullanıp kapattığınızda oluşur."),
                var time when time < PerfSession.Minimum =>
                    L.F("Ölçülüyor… {0} dk. Açılıştan sonraki ilk 2 dakika sayılmaz; rapor için en az 3 dakika ölçüm gerekir.", (int)time.Value.TotalMinutes),
                var time => L.F("Ölçülüyor… {0} dk. Rapor makine kapanınca oluşur; isterseniz şimdi de çıkarabilirsiniz.", (int)time!.Value.TotalMinutes)
            };
        }

        private void RefreshReport()
        {
            PerfReport? report = Record?.Last;

            if (report == null || machine == null)
            {
                ReportRows = Array.Empty<PerfRow>();
                Changes = Array.Empty<PerfChange>();
                Findings = Array.Empty<string>();
                ReportTitle = "";
                ChangeNote = "";
            }
            else
            {
                PerfReport? previous = Record!.Previous;
                VirtualMachine model = machine.Model;

                ReportTitle = L.F("{0} tarihli oturum · {1} dk ölçüm", report.Started.ToString("g"), report.Minutes);
                ReportRows = Rows(report, previous);

                PerfHost? host = perfProbe?.Invoke();
                Changes = host == null
                    ? Array.Empty<PerfChange>()
                    : PerformanceAnalyzer.Changes(report, model, host.Resources);
                Findings = host == null ? Array.Empty<string>() : PerformanceAnalyzer.Findings(report, host);

                bool changed = model.CPUs != report.Cpus || model.MemoryMiB != report.MemoryMiB ||
                    PerformanceAdvisor.DiskController(model) != report.DiskController;

                ChangeNote = changed
                    ? L.T("Ayarlar bu ölçümden sonra değişti. Etkisini görmek için makineyi yeniden kullanın; yeni rapor bu sonuçlarla yan yana gösterilir.")
                    : Changes.Count == 0
                        ? L.T("Bu ölçüme göre değiştirilecek bir ayar yok.")
                        : "";
            }

            OnPropertyChanged(nameof(HasReport));
            OnPropertyChanged(nameof(HasPrevious));
            OnPropertyChanged(nameof(HasChanges));
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(AutoApply));
            RefreshMeasurement();
        }

        private static IReadOnlyList<PerfRow> Rows(PerfReport report, PerfReport? previous)
        {
            PerfRow Row(string label, Func<PerfReport, string> value) =>
                new(label, value(report), previous == null ? "" : value(previous));

            string Percent(double share) => L.F("%{0:0}", share * 100);

            var rows = new List<PerfRow>
            {
                Row(L.T("Ayarlar"), r => $"{r.Cpus} vCPU · {r.MemoryMiB / 1024} GB · {(r.DiskController == "nvme" ? "NVMe" : "SATA")}"),
                Row(L.T("Kullanılan çekirdek (ortalama / en yoğun)"), r => $"{r.CoresUsed:0.0} / {r.CoresPeak:0.0}"),
                Row(L.T("Bilgisayarın işlemci yükü"), r => Percent(r.HostBusy)),
                Row(L.T("Windows'ta boş bellek"), r => $"{r.FreeMemoryGiB:0.0} GB"),
                Row(L.T("2 GB'tan az bellek kalan süre"), r => Percent(r.LowMemoryShare))
            };

            if (report.Graphics != null)
            {
                string Count(PerfReport r, Func<GraphicsCounters, long> pick) =>
                    r.Graphics == null ? "—" : pick(r.Graphics).ToString("N0");

                rows.Add(Row(L.T("Ekrana basılan kare"), r => Count(r, g => g.Frames)));
                rows.Add(Row(L.T("Karşılanamayan ekran yenilemesi"), r => Count(r, g => g.DroppedRefreshes)));
                rows.Add(Row(L.T("Geciken gölgelendirici"), r => Count(r, g => g.SlowPipelines)));
            }

            return rows;
        }

        /// <summary>Oturum bittiğinde çağrılır; yalnızca kullanıcı izin verdiyse ayar değiştirir.</summary>
        public async Task ReportReadyAsync(VirtualMachineViewModel target)
        {
            if (machine?.FolderPath == target.FolderPath)
                RefreshReport();

            PerfRecord record = Reports.For(target.FolderPath);

            if (!record.AutoApply || IsRunning || perfProbe == null || record.Last == null)
                return;

            PerfChange[] safe = PerformanceAnalyzer
                .Changes(record.Last, target.Model, perfProbe().Resources)
                .Where(c => c.Safe).ToArray();

            if (safe.Length > 0)
                await OptimizeAsync(target, safe, ask: false);
        }

        public async Task OptimizeAsync(
            VirtualMachineViewModel target, IReadOnlyList<PerfChange> wanted, bool ask)
        {
            string list = string.Join(Environment.NewLine, wanted.Select(c => "• " + c.Title));
            bool disk = wanted.Any(c => c.Fix == PerfFix.UseNvme);

            // Disk bağlantısı değişirken önce geri dönülebilecek bir nokta bırakılır.
            bool snapshot = disk && CanSnapshot(target);

            if (ask && !confirm(L.F("\"{0}\" için şu değişiklikler uygulansın mı?\n\n{1}", target.Name, list) +
                (disk ? "\n\n" + L.T("Disk içeriği değişmez. Makine açılmazsa \"Geri Al\" ile SATA'ya dönebilirsiniz.") : "") +
                (snapshot ? "\n" + L.T("Önce diskin anlık görüntüsü alınır.") : "")))
            {
                return;
            }

            VmSettings current = VmSettings.From(target.Model);
            var before = new PerfUndo(current.Cpus, current.MemoryMiB, PerformanceAdvisor.DiskController(target.Model));
            VmSettings next = current;

            foreach (PerfChange change in wanted)
            {
                next = change.Fix switch
                {
                    PerfFix.Cpus => next with { Cpus = change.To },
                    PerfFix.Memory => next with { MemoryMiB = change.To },
                    _ => next
                };
            }

            await ApplyAsync(target,
                L.F("Optimizasyon uygulanıyor ({0})…", string.Join(", ", wanted.Select(c => c.Title))),
                current, next, disk ? "nvme" : null, snapshot,
                () => Reports.For(target.FolderPath).Undo = before,
                L.T("Optimizasyon uygulandı; sonraki başlatmada geçerli olur."));
        }

        // Dahili anlık görüntü yalnızca qcow2 disklerde olur.
        private static bool CanSnapshot(VirtualMachineViewModel target) =>
            target.Model.Settings.GetValueOrDefault(".disk_format", "qcow2") == "qcow2";

        public static string SnapshotNameAt(DateTime time) => "pomona-oncesi-" + time.ToString("yyyyMMdd-HHmmss");

        private async Task<bool> TakeSnapshotAsync(VirtualMachineViewModel target)
        {
            string name = SnapshotNameAt(DateTime.Now);
            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            try
            {
                await snapshotTool.ChangeAsync(SnapshotAction.Create, disk, name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                showWarning(L.T("Anlık görüntü alınamadı; hiçbir ayar değiştirilmedi.\n\n") + ex.Message);
                return false;
            }

            await ReadSnapshotsAsync(target);
            return true;
        }

        private async Task UndoAsync()
        {
            VirtualMachineViewModel target = machine!;
            PerfRecord record = Record!;
            PerfUndo undo = record.Undo!;

            if (!confirm(L.F("\"{0}\" optimizasyondan önceki ayarlarına dönsün mü?\n\n{1} vCPU · {2} GB · {3}\n\nKendiliğinden uygulama açıksa kapatılır.",
                    target.Name, undo.Cpus, undo.MemoryMiB / 1024, undo.DiskController == "nvme" ? "NVMe" : "SATA")))
            {
                return;
            }

            VmSettings current = VmSettings.From(target.Model);
            string disk = PerformanceAdvisor.DiskController(target.Model);

            await ApplyAsync(target, L.T("Önceki ayarlar geri yükleniyor…"),
                current, current with { Cpus = undo.Cpus, MemoryMiB = undo.MemoryMiB },
                disk == undo.DiskController ? null : undo.DiskController, false,
                () =>
                {
                    record.Undo = null;
                    record.AutoApply = false;
                },
                L.T("Önceki ayarlar geri yüklendi."));
        }

        private async Task ApplyAsync(
            VirtualMachineViewModel target, string text, VmSettings current, VmSettings next,
            string? diskController, bool snapshot, Action succeeded, string done)
        {
            await LongAsync(() => run(target, text, true, async name =>
            {
                // Görüntü alınamazsa hiçbir ayar değişmez.
                if (snapshot && !await TakeSnapshotAsync(target))
                    return false;

                var arguments = new List<string>(ManageCommands.Set(name, current, next) ?? new[] { "set", name });

                if (diskController != null)
                    arguments.AddRange(new[] { "--disk-controller", diskController });

                // Geri alınacak bir şey kalmadıysa komut çalıştırılmaz.
                if (arguments.Count > 2 && !await ExecuteAsync(arguments.ToArray()))
                    return false;

                succeeded();
                Reports.Save();
                Status = done;
                return true;
            }), cancellable: false);

            RefreshReport();
        }
    }
}
