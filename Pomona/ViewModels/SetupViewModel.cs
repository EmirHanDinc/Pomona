using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Pomona.Services;

namespace Pomona.ViewModels
{
    public record ComponentRow(string Name, string Detail, bool Ok, bool Required)
    {
        public bool IsMissing => !Ok && Required;
        public bool IsWarning => !Ok && !Required;
        public string State => Ok ? L.T("Hazır") : Required ? L.T("Eksik") : L.T("Uyarı");
    }

    public record SetupOptions(
        Func<ComponentSet> Find,
        Func<bool> HypervisorReady,
        Func<bool> VulkanPresent,
        RuntimeInstaller Installer,
        Func<string, bool> Confirm,
        // Verilirse kurulum uyumluluk denetimiyle başlar.
        Func<Task<HostSpecs>>? Probe = null,
        Action? Accepted = null,
        // Verilmezse Windows özelliğine dokunulmaz.
        Func<Task<int>>? EnableHypervisor = null);

    /// <summary>İlk açılış: bileşenleri denetler, eksikleri kurar.</summary>
    public class SetupViewModel : ViewModelBase
    {
        private readonly SetupOptions options;
        private CancellationTokenSource? cancellation;
        private IReadOnlyList<ComponentRow> components = Array.Empty<ComponentRow>();
        private string status = "";
        private bool isRunning;
        private bool softwareReady;
        private bool hypervisorReady;
        private bool isCompatibilityStep;
        private bool restartNeeded;
        private bool isChecking;
        private HostReport? report;

        public SetupViewModel(SetupOptions options)
        {
            this.options = options;

            InstallCommand = new RelayCommand(
                async _ => await InstallAsync(), _ => !IsRunning && (!SoftwareReady || NeedsHypervisor));
            RecheckCommand = new RelayCommand(_ => Check(), _ => !IsRunning);
            CancelCommand = new RelayCommand(_ => cancellation?.Cancel(), _ => cancellation is not null);
            ContinueCommand = new RelayCommand(
                _ => Completed?.Invoke(this, EventArgs.Empty), _ => !IsRunning && SoftwareReady);

            AcceptCommand = new RelayCommand(
                _ => Accept(), _ => !isChecking && Report?.CanInstall != false);
            RetryCommand = new RelayCommand(async _ => await CheckCompatibilityAsync(), _ => !isChecking);

            Check();

            if (options.Probe != null)
            {
                IsCompatibilityStep = true;
                _ = CheckCompatibilityAsync();
            }
        }

        public ICommand AcceptCommand { get; }
        public ICommand RetryCommand { get; }

        /// <summary>İlk adım: bilgisayar uygun mu? Onaydan sonra bileşenler gösterilir.</summary>
        public bool IsCompatibilityStep
        {
            get => isCompatibilityStep;
            private set
            {
                Set(ref isCompatibilityStep, value);
                OnPropertyChanged(nameof(IsComponentStep));
                OnPropertyChanged(nameof(Subtitle));
            }
        }

        public bool IsComponentStep => !IsCompatibilityStep;

        public string Subtitle => IsCompatibilityStep
            ? L.T("1/2 · Önce bilgisayarınız denetlenir. Bu adımda hiçbir şey indirilmez.")
            : L.T("2/2 · Gerekli bileşenler denetlenir.");

        public HostReport? Report
        {
            get => report;
            private set => Set(ref report, value);
        }

        public async Task CheckCompatibilityAsync()
        {
            isChecking = true;
            Status = L.T("Bilgisayar denetleniyor…");

            try
            {
                Report = HostAdvisor.Assess(await options.Probe!());

                Status = !Report.CanInstall
                    ? L.T("Bu bilgisayar gereken koşulları karşılamıyor, kurulum yapılmayacak.")
                    : Report.Verdict == Verdict.Good
                        ? L.T("Her şey uygun.")
                        : L.T("Kuruluma devam edebilirsiniz; işaretli maddelere dikkat edin.");
            }
            catch (Exception exception)
            {
                // Denetim yapılamaması kurulumu engellemez.
                Report = null;
                Status = L.T("Denetim yapılamadı: ") + exception.Message;
            }
            finally
            {
                isChecking = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void Accept()
        {
            options.Accepted?.Invoke();
            IsCompatibilityStep = false;
            Status = "";
            Check();

            // Eksik varsa onay sorulup hepsi birden kurulur.
            if (!SoftwareReady || NeedsHypervisor)
                _ = InstallAsync();
        }

        private bool NeedsHypervisor =>
            options.EnableHypervisor != null && !HypervisorReady && !restartNeeded;

        /// <summary>Kullanıcı "Programı Aç" dediğinde.</summary>
        public event EventHandler? Completed;

        public ICommand InstallCommand { get; }
        public ICommand RecheckCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand ContinueCommand { get; }

        public IReadOnlyList<ComponentRow> Components
        {
            get => components;
            private set => Set(ref components, value);
        }

        public string Status
        {
            get => status;
            private set => Set(ref status, value);
        }

        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                Set(ref isRunning, value);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>reims-ctl, reims-util ve QEMU var mı?</summary>
        public bool SoftwareReady
        {
            get => softwareReady;
            private set => Set(ref softwareReady, value);
        }

        public bool HypervisorReady
        {
            get => hypervisorReady;
            private set => Set(ref hypervisorReady, value);
        }

        public bool EverythingReady => SoftwareReady && HypervisorReady;

        public void Check()
        {
            ComponentSet set = options.Find();
            HypervisorReady = options.HypervisorReady();
            SoftwareReady = set.IsComplete;
            bool vulkan = options.VulkanPresent();

            Components = new[]
            {
                Row("reims-ctl", set.HasReimsCtl, set.Source, set.ReimsCtl),
                Row("reims-util", set.HasReimsUtil, set.Source, set.ReimsUtil),
                Row("QEMU", set.HasQemu, set.Source, set.QemuSystem),
                new ComponentRow(
                    "Windows Hypervisor Platform",
                    HypervisorReady
                        ? L.T("Açık")
                        : L.T("Kapalı. Açtıktan sonra Windows'u yeniden başlatın; yine kapalıysa BIOS'ta sanallaştırmayı açın."),
                    HypervisorReady, true),
                new ComponentRow(
                    L.T("Vulkan ekran sürücüsü"),
                    vulkan ? L.T("Bulundu") : L.T("Bulunamadı. Ekran kartı sürücünüzü güncelleyin."),
                    vulkan, false)
            };

            CommandManager.InvalidateRequerySuggested();
        }

        private static ComponentRow Row(string name, bool ok, string source, string path) =>
            new(name, ok ? $"{source}: {path}" : L.T("Kurulu değil"), ok, true);

        /// <summary>Eksik olan her şeyi tek onayla kurar: Windows özelliği ve bileşen paketi.</summary>
        public async Task InstallAsync()
        {
            bool software = !SoftwareReady;
            bool hypervisor = NeedsHypervisor;

            if (IsRunning || (!software && !hypervisor))
                return;

            cancellation = new CancellationTokenSource();
            IsRunning = true;
            var results = new List<string>();

            try
            {
                RuntimePackage? package = null;
                var steps = new List<string>();

                if (hypervisor)
                {
                    steps.Add(L.T("• Windows Hypervisor Platform açılacak (yönetici izni istenir, sonrasında bilgisayarı yeniden başlatmanız gerekir)"));
                }

                if (software)
                {
                    package = options.Installer.Package;

                    steps.Add(L.F("• {0} projesinden {1} ({2} MB) indirilip kurulacak (reims-ctl, reims-util, QEMU)", RuntimeInstaller.ProjectPage, package.FileName, package.Size >> 20));
                }

                if (!options.Confirm(
                        L.T("Bilgisayarı hazırlamak için şunlar yapılacak:\n\n") +
                        string.Join("\n\n", steps) + L.T("\n\nDevam edilsin mi?")))
                {
                    results.Add(L.T("Kurulum yapılmadı."));
                    return;
                }

                // Yönetici izni penceresi, kullanıcı ekran başındayken ilk sırada çıkar.
                if (hypervisor)
                    results.Add(await EnableHypervisorAsync());

                if (package != null)
                {
                    await options.Installer.InstallAsync(
                        package, new Progress<string>(text => { if (IsRunning) Status = text; }),
                        cancellation.Token);

                    results.Add(L.F("Bileşenler kuruldu ({0}).", package.Version));
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                results.Add(L.T("Kurulum iptal edildi."));
            }
            catch (Exception exception) when (
                exception is HttpRequestException or IOException or InvalidDataException or
                    UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
            {
                results.Add(L.F("Kurulum başarısız: {0}", exception.Message));
            }
            finally
            {
                cancellation.Dispose();
                cancellation = null;
                Status = string.Join(" ", results);
                IsRunning = false;
                Check();
                OnPropertyChanged(nameof(EverythingReady));
            }
        }

        private async Task<string> EnableHypervisorAsync()
        {
            try
            {
                Status = L.T("Windows özelliği açılıyor…");
                int code = await options.EnableHypervisor!();

                // 3010 = başarılı, yeniden başlatma gerekli.
                if (code is not (0 or 3010))
                    return L.F("Windows özelliği açılamadı (dism çıkış kodu {0}).", code);

                restartNeeded = true;
                return L.T("Windows özelliği açıldı: bilgisayarı yeniden başlatın.");
            }
            catch (Win32Exception exception)
            {
                // Kullanıcı yönetici iznini reddetti.
                return L.F("Windows özelliği açılamadı: {0}", exception.Message);
            }
        }
    }
}
