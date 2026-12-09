using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>"reims-ctl set --gpu" değeri ve listede görünen adı.</summary>
    public sealed record GpuChoice(string Value, string Title)
    {
        public override string ToString() => Title;

        /// <summary>"reims-ctl gpus" çıktısındaki " 1. Ad  [kimlik]  dosya" satırları.</summary>
        public static IReadOnlyList<GpuChoice> Parse(string? output)
        {
            var found = Regex.Matches(output ?? "", @"(?m)^\s*(\d+)\.\s+(.+?)\s+\[[0-9a-fA-F:]+\]")
                .Select(m => new GpuChoice(m.Groups[1].Value, m.Groups[2].Value))
                .ToList();

            if (found.Count > 1)
                found.Insert(0, new GpuChoice("auto", L.T("Otomatik (harici kart)")));

            return found.Count > 1 ? found : Array.Empty<GpuChoice>();
        }
    }

    /// <summary>Rapor tablosunun satırı; Previous bir önceki oturumun değeri.</summary>
    public sealed record PerfRow(string Label, string Value, string Previous);

    // PERFORMANS sekmesi
    public partial class ManageViewModel
    {
        private Func<PerfHost>? perfProbe;
        private Func<Task<string?>>? listGpus;
        private Action? openDisplaySettings;
        private IReadOnlyList<PerfTip> perfTips = Array.Empty<PerfTip>();
        private IReadOnlyList<GpuChoice> gpuChoices = Array.Empty<GpuChoice>();
        private GpuChoice? selectedGpu;
        private bool gpusRequested;

        public RelayCommand FixCommand { get; private set; } = null!;
        public RelayCommand SetGpuCommand { get; private set; } = null!;

        public IReadOnlyList<PerfTip> PerfTips
        {
            get => perfTips;
            private set
            {
                if (Set(ref perfTips, value))
                    OnPropertyChanged(nameof(NoPerfTips));
            }
        }

        public bool NoPerfTips => PerfTips.Count == 0;

        public IReadOnlyList<GpuChoice> GpuChoices
        {
            get => gpuChoices;
            private set
            {
                if (Set(ref gpuChoices, value))
                    OnPropertyChanged(nameof(HasGpuChoice));
            }
        }

        public bool HasGpuChoice => GpuChoices.Count > 0;

        public GpuChoice? SelectedGpu
        {
            get => selectedGpu;
            set => Change(ref selectedGpu, value);
        }

        private void InitializePerformance(ManageOptions options)
        {
            perfProbe = options.PerfProbe;
            listGpus = options.ListGpus;
            openDisplaySettings = options.OpenDisplaySettings;

            FixCommand = new RelayCommand(
                p => _ = FixAsync((PerfTip)p!),
                p => p is PerfTip tip && CanFix(tip));
            SetGpuCommand = Command(SetGpuAsync, () => CanModify && SelectedGpu != null);
            InitializeReport(options);
        }

        private bool CanFix(PerfTip tip) => tip.Fix switch
        {
            PerfFix.DisplaySettings => true,
            // Takılı installer varken OpenCore onu başlatabilir.
            PerfFix.UseNvme or PerfFix.UseSata => CanModify && !HasInstaller,
            PerfFix.Cpus or PerfFix.Memory => CanModify,
            _ => false
        };

        private void RefreshPerformance()
        {
            PerfTips = machine != null && perfProbe != null
                ? PerformanceAdvisor.Assess(machine.Model, perfProbe())
                : Array.Empty<PerfTip>();
            RefreshReport();

            if (machine != null && listGpus != null && !gpusRequested)
            {
                gpusRequested = true;
                _ = LoadGpusAsync();
            }
        }

        private async Task LoadGpusAsync() => GpuChoices = GpuChoice.Parse(await listGpus!());

        public async Task FixAsync(PerfTip tip)
        {
            if (tip.Fix == PerfFix.DisplaySettings)
            {
                openDisplaySettings?.Invoke();
                return;
            }

            VirtualMachineViewModel target = machine!;
            VmSettings current = VmSettings.From(target.Model);

            string question = tip.Fix switch
            {
                PerfFix.UseNvme => L.F("\"{0}\" diski NVMe'ye geçirilsin mi?\n\nDisk içeriği değişmez. Makine açılmazsa aynı yerden SATA'ya dönebilirsiniz.", target.Name),
                PerfFix.UseSata => L.F("\"{0}\" diski SATA'ya geri alınsın mı?", target.Name),
                _ => L.F("\"{0}\" için uygulansın mı: {1}?", target.Name, tip.Action)
            };

            if (!confirm(question))
                return;

            await ReimsAsync(target, L.T("Ayarlar kaydediliyor…"), true,
                name => tip.Fix switch
                {
                    PerfFix.UseNvme => ManageCommands.DiskController(name, "nvme"),
                    PerfFix.UseSata => ManageCommands.DiskController(name, "ahci"),
                    PerfFix.Cpus => ManageCommands.Set(name, current, current with { Cpus = tip.Value })!,
                    _ => ManageCommands.Set(name, current, current with { MemoryMiB = tip.Value })!
                },
                L.T("Ayarlar kaydedildi; sonraki başlatmada geçerli olur."));
        }

        private async Task SetGpuAsync()
        {
            VirtualMachineViewModel target = machine!;
            GpuChoice gpu = SelectedGpu!;

            if (!confirm(L.F("\"{0}\" için uygulansın mı: {1}?", target.Name, gpu.Title)))
                return;

            await ReimsAsync(target, L.T("Ayarlar kaydediliyor…"), true,
                name => ManageCommands.Gpu(name, gpu.Value),
                L.T("Ayarlar kaydedildi; sonraki başlatmada geçerli olur."));
        }
    }
}
