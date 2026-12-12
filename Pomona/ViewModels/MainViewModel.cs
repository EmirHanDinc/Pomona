using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;
using Pomona.Services;

namespace Pomona.ViewModels
{
    public enum Page
    {
        Overview,
        Machines,
        Details,
        Create,
        Guest,
        Settings,
        Logs,
        System
    }

    /// <summary>Yeni Makine ekranının dış bağımlılıkları.</summary>
    /// <summary>Linux ve Windows makineleri: çalıştırıcı, ISO seçici ve bağlantı açıcı.</summary>
    public sealed record GuestOptions(
        GuestRunner Runner, Func<string?> PickIso, Action<string> OpenLink,
        System.Net.Http.HttpClient? Http = null);

    public sealed record CreateOptions(
        string VmDirectory,
        IReadOnlyList<string> InstallerDirectories,
        Func<string, HostInfo> ReadHost,
        Func<string?> PickInstaller,
        bool CustomVmDirectory = false);

    public class MainViewModel : ViewModelBase
    {
        private readonly ScanLocationStore locations;
        private readonly VmScanner scanner;
        private readonly IVmBackend backend;
        private readonly Func<string?> pickFolder;
        private readonly Action<string> showWarning;
        private readonly Func<string, bool> confirm;
        private readonly Func<HostInfo> readHost;
        private readonly AppLog log;
        private readonly MacVersions versions;
        private readonly PerformanceMonitor? monitor;
        private readonly Func<int, Task<string?>>? checkWindow;
        private string lastScanSummary = "";

        // Anahtar klasör yolu: yeniden tarama süren işlemi kaybettirmez.
        private readonly Dictionary<string, VmOperation> operations =
            new(StringComparer.OrdinalIgnoreCase);

        private StatusQueryResult? lastStatus;
        private Task? statusRefresh;
        private bool isScanning;
        private bool rescanRequested;
        private bool machineRunning;

        // Kendiliğinden (veya misafirden) kapanmayı fark etmek için son bilinen durumlar.
        private readonly Dictionary<string, VmState> lastStates = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> restarting = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> paused = new(StringComparer.OrdinalIgnoreCase);

        private Page currentPage = Page.Overview;
        private VirtualMachineViewModel? selectedMachine;
        private string scanStatus = L.T("Henüz tarama yapılmadı.");
        private string? scanErrors;
        private int totalCount;
        private string totalMemory = "0 GB";
        private string runningCount = "—";
        private string stoppedCount = "—";
        private string infrastructureStatus = L.T("Altyapı durumu henüz doğrulanmadı");
        private bool infrastructureOk;

        public MainViewModel(
            ScanLocationStore locations,
            VmScanner scanner,
            IVmBackend backend,
            Func<string?> pickFolder,
            Action<string> showWarning,
            Func<string, bool> confirm,
            CreateOptions create,
            ManageOptions? manage = null,
            SettingsOptions? settings = null,
            AppLog? log = null,
            Func<Task<HostSpecs>>? probeHost = null,
            Func<int, Task<string?>>? checkWindow = null,
            ReportOptions? report = null,
            UpdateViewModel? updates = null,
            MacVersions? versions = null,
            GuestOptions? guests = null)
        {
            this.log = log ??= new AppLog();
            this.checkWindow = checkWindow;
            backend = new LoggingBackend(backend, log);

            // Kullanıcıya gösterilen her uyarı günlüğe de yazılır.
            Action<string> show = showWarning;
            showWarning = message =>
            {
                log.Warn(L.T("Uyarı"), message);
                show(message);
            };

            this.locations = locations;
            this.scanner = scanner;
            this.backend = backend;
            this.pickFolder = pickFolder;
            this.showWarning = showWarning;
            this.confirm = confirm;
            readHost = () => create.ReadHost(create.VmDirectory);

            Details = new DetailsViewModel(showWarning);

            Create = new CreateMachineViewModel(
                backend,
                create.VmDirectory,
                create.InstallerDirectories,
                create.ReadHost,
                create.PickInstaller,
                showWarning,
                confirm,
                KnownNames,
                MachineCreatedAsync,
                create.CustomVmDirectory);

            Manage = new ManageViewModel(
                backend,
                manage ?? new ManageOptions("", _ => null),
                create.VmDirectory,
                create.PickInstaller,
                showWarning,
                confirm,
                KnownNames,
                () => Machines,
                RunManagedAsync,
                ScanAsync);

            if (manage?.Sample != null)
            {
                monitor = new PerformanceMonitor(manage.Sample, Manage.Reports);
                Manage.Monitor = monitor;
            }

            Settings = new SettingsViewModel(
                settings ?? new SettingsOptions(
                    new SettingsStore(), null, _ => pickFolder(), _ => null, "", ""),
                locations, showWarning, ScanAsync, log);

            Logs = new LogsViewModel(log, () => Machines, showWarning, report);
            Updates = updates ?? new UpdateViewModel();
            Downloads = new DownloadsViewModel(
                create.InstallerDirectories, () => Machines, () => Create.IsRunning, confirm, showWarning, log);
            this.versions = versions ??= new MacVersions();

            Create.Started = () => CurrentPage = Page.Machines;

            if (guests != null)
            {
                Guests = new GuestCreateViewModel(
                    guests.Runner, create.ReadHost(create.VmDirectory), guests.PickIso, guests.OpenLink,
                    showWarning, KnownNames, MachineCreatedAsync, guests.Http, confirm);
                Guests.Created = () => CurrentPage = Page.Machines;
            }

            Create.Created = (folder, version) =>
            {
                this.versions.Forget(folder);
                Manage.Reports.Forget(folder);
                Manage.Backups.Forget(folder);

                if (version != null)
                    this.versions.Remember(folder, version);
            };

            Host = new SystemViewModel(
                probeHost ?? (() => HostProbe.ReadAsync(create.VmDirectory, null)),
                suggestion =>
                {
                    CurrentPage = Page.Create;
                    Create.Apply(suggestion);
                },
                log);

            StartCommand = MachineCommand(StartAsync, m => m.CanStart);
            ShutdownCommand = MachineCommand(ShutdownAsync, m => m.CanStop);
            RestartCommand = MachineCommand(RestartAsync, m => m.CanStop);
            ForceStopCommand = MachineCommand(ForceStopAsync, m => m.CanForceStop);

            PauseCommand = MachineCommand(PauseAsync, m => m.CanPause);
            ResumeCommand = MachineCommand(ResumeAsync, m => m.CanResume);

            CancelWaitCommand = new RelayCommand(p =>
            {
                if (p is VirtualMachineViewModel machine &&
                    operations.TryGetValue(machine.FolderPath, out VmOperation? operation) &&
                    operation.IsWaitingForShutdown)
                {
                    End(machine.FolderPath, operation);
                    operation.Cancellation.Cancel();
                }
            });

            NavigateCommand = new RelayCommand(p =>
            {
                if (p is Page page)
                    CurrentPage = page;
            });

            OpenDetailsCommand = new RelayCommand(p =>
            {
                if (p is VirtualMachineViewModel machine)
                {
                    // Aynı makine yeniden açılırsa dosyalar tekrar okunur.
                    if (SelectedMachine == machine)
                        _ = Details.Show(machine);
                    else
                        SelectedMachine = machine;

                    Details.Sample();
                    CurrentPage = Page.Details;
                }
            });

            ScanCommand = new RelayCommand(_ => _ = ScanAsync(), _ => !isScanning);
            AddLocationCommand = new RelayCommand(_ => AddLocation());
        }

        /// <summary>Pomona'dan başlatılan makinenin çalıştığı doğrulandı: klasör ve QEMU süreci.</summary>
        public event Action<string, int>? MachineStarted;

        public ObservableCollection<VirtualMachineViewModel> Machines { get; } = new();
        public CreateMachineViewModel Create { get; }
        public GuestCreateViewModel? Guests { get; }
        public DetailsViewModel Details { get; }
        public ManageViewModel Manage { get; }
        public SettingsViewModel Settings { get; }
        public LogsViewModel Logs { get; }
        public SystemViewModel Host { get; }
        public UpdateViewModel Updates { get; }
        public DownloadsViewModel Downloads { get; }

        /// <summary>Çalışan bir makine kapandı (yeniden başlatma sayılmaz): makinenin adı.</summary>
        public event Action<string>? MachineStopped;

        public RelayCommand NavigateCommand { get; }
        public RelayCommand OpenDetailsCommand { get; }
        public RelayCommand ScanCommand { get; }
        public RelayCommand AddLocationCommand { get; }
        public RelayCommand StartCommand { get; }
        public RelayCommand ShutdownCommand { get; }
        public RelayCommand RestartCommand { get; }
        public RelayCommand ForceStopCommand { get; }
        public RelayCommand CancelWaitCommand { get; }
        public RelayCommand PauseCommand { get; }
        public RelayCommand ResumeCommand { get; }

        /// <summary>Makine klasörü ve QMP komutu; yanıt alınamazsa null.</summary>
        public Func<string, string, int?, Task<string?>> Qmp { get; set; } = QmpClient.ExecuteAsync;

        /// <summary>Eksik bileşenler; pencere olmadan (testlerde) yoktur.</summary>
        public SystemCheckViewModel? SystemCheck { get; set; }

        /// <summary>Windows Hiper Yönetici Platformu kullanılabiliyor mu?</summary>
        public Func<bool> HypervisorReady { get; set; } = () => true;

        /// <summary>Kısa açıklama ve ayrıntısıyla hata; verilmezse düz uyarı gösterilir.</summary>
        public Action<string, string>? ShowFailure { get; set; }

        public Page CurrentPage
        {
            get => currentPage;
            set
            {
                if (!Set(ref currentPage, value))
                    return;

                if (value == Page.Create)
                    Create.RefreshHost();
                else if (value == Page.Settings)
                {
                    Settings.Refresh();
                    SystemCheck?.Refresh();
                    Downloads.Refresh();
                }
                else if (value == Page.Logs)
                    Logs.Refresh();
                else if (value == Page.System)
                    _ = Host.RefreshAsync();
            }
        }

        public VirtualMachineViewModel? SelectedMachine
        {
            get => selectedMachine;
            private set
            {
                if (Set(ref selectedMachine, value))
                {
                    _ = Details.Show(value);
                    Manage.Show(value);
                }
            }
        }

        public string ScanStatus
        {
            get => scanStatus;
            private set => Set(ref scanStatus, value);
        }

        public string? ScanErrors
        {
            get => scanErrors;
            private set => Set(ref scanErrors, value);
        }

        public int TotalCount
        {
            get => totalCount;
            private set => Set(ref totalCount, value);
        }

        public string TotalMemory
        {
            get => totalMemory;
            private set => Set(ref totalMemory, value);
        }

        public string RunningCount
        {
            get => runningCount;
            private set => Set(ref runningCount, value);
        }

        public string StoppedCount
        {
            get => stoppedCount;
            private set => Set(ref stoppedCount, value);
        }

        public string InfrastructureStatus
        {
            get => infrastructureStatus;
            private set => Set(ref infrastructureStatus, value);
        }

        public bool InfrastructureOk
        {
            get => infrastructureOk;
            private set => Set(ref infrastructureOk, value);
        }

        /// <summary>Windows'un kapanmaması ve uyumaması gereken bir durum varsa nedeni.</summary>
        public string? ProtectionReason =>
            machineRunning
                ? L.T("Sanal makine çalışıyor. Önce makinede macOS'u kapatın.")
                : Manage.IsRunning || Create.IsRunning
                    ? L.T("Pomona bir sanal makine üzerinde işlem yapıyor. Bitmesini bekleyin.")
                    : null;

        public async Task InitializeAsync(bool scan = true)
        {
            try
            {
                locations.Load();
            }
            catch (Exception ex)
            {
                showWarning(L.T("Kayıtlı konumlar yüklenemedi:\n") + ex.Message);
            }

            if (scan)
                await ScanAsync();
            else
                ScanStatus = L.T("Otomatik tarama kapalı. Makineleri görmek için Tara'ya basın.");
        }

        public async Task ScanAsync()
        {
            // Tarama sürerken gelen istek, bitince bir tur daha olarak çalışır.
            if (isScanning)
            {
                rescanRequested = true;
                return;
            }

            isScanning = true;

            try
            {
                do
                {
                    rescanRequested = false;
                    ScanStatus = L.T("Taranıyor…");

                    string[] snapshot = locations.Locations.Append(GuestStore.Root).ToArray();
                    ScanResult result = await Task.Run(() => scanner.Scan(snapshot));

                    Show(result);
                }
                while (rescanRequested);

                await RefreshStatesAsync();
            }
            catch (Exception ex)
            {
                ScanStatus = L.T("Tarama başarısız oldu.");
                showWarning(L.T("Tarama sırasında hata oluştu:\n") + ex.Message);
            }
            finally
            {
                isScanning = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>Çalışma durumunu yeniler. Aynı anda tek sorgu çalışır.</summary>
        public Task RefreshStatesAsync()
        {
            if (statusRefresh is { IsCompleted: false })
                return statusRefresh;

            return statusRefresh = QueryStatesAsync();
        }

        private async Task QueryStatesAsync()
        {
            try
            {
                lastStatus = await backend.GetStatesAsync();
            }
            catch (Exception ex)
            {
                lastStatus = new StatusQueryResult(
                    new Dictionary<string, VmRuntimeStatus>(), ex.Message);
            }

            ApplyStates();
            await ReadPausedAsync();
            TrackPerformance();

            // Sorgu başarısızsa son doğrulanan durum korunur; koruma yanlışlıkla kalkmaz.
            if (lastStatus is { Error: null })
                machineRunning = lastStatus.ByDirectory.Values.Any(s => s.State == VmState.Running);

            OnPropertyChanged(nameof(ProtectionReason));
        }

        // PERFORMANS: yalnızca taze durum sorgusundan sonra ölçülür.

        private void TrackPerformance()
        {
            if (monitor == null || lastStatus is not { Error: null })
                return;

            foreach (VirtualMachineViewModel machine in Machines.Where(m => !m.IsGuest).ToArray())
            {
                if (machine.State == VmState.Running && machine.Pid is int pid)
                {
                    monitor.Running(machine.Model, pid);
                }
                else if (machine.State == VmState.Stopped)
                {
                    (PerfReport? report, bool first) = monitor.Stopped(machine.FolderPath);

                    if (report != null)
                        _ = ReportReadyAsync(machine.FolderPath, first);
                }
            }

            Manage.RefreshMeasurement();
        }

        private async Task ReportReadyAsync(string path, bool first)
        {
            // Durum sorgusu bitmeden ayar değiştirilmez.
            await Task.Yield();

            VirtualMachineViewModel? machine = Machines.FirstOrDefault(m =>
                m.FolderPath.Equals(path, StringComparison.OrdinalIgnoreCase));

            if (machine == null)
                return;

            log.Info(machine.Name, L.T("Performans raporu hazır."));

            // İlk rapor kendiliğinden gösterilir; yarım kalan bir formdan uzaklaştırılmaz.
            if (first && !Manage.IsRunning && CurrentPage is Page.Overview or Page.Machines or Page.Details)
            {
                OpenDetailsCommand.Execute(machine);
                Manage.ShowPerformanceTab = true;
            }

            await Manage.ReportReadyAsync(machine);
        }

        /// <summary>Program kapanırken süren ölçümlerin raporunu saklar.</summary>
        public void SavePerformance() => monitor?.SaveAll();

        private void Show(ScanResult result)
        {
            string? selectedPath = SelectedMachine?.FolderPath;

            Machines.Clear();

            foreach (VirtualMachine vm in result.Machines)
            {
                // Oluşturulmakta olan makine, hazır olmadan başlatılamasın.
                if (vm.FolderPath.Equals(Create.PendingFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                vm.MacVersion = versions.For(vm.FolderPath, vm.Installer);
                Machines.Add(new VirtualMachineViewModel(vm) { LastBackup = Manage.Backups.For(vm.FolderPath) });
            }

            ApplyStates();

            if (selectedPath != null)
            {
                SelectedMachine = Machines.FirstOrDefault(m =>
                    m.FolderPath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase));

                if (SelectedMachine == null && CurrentPage == Page.Details)
                    CurrentPage = Page.Machines;
            }

            TotalCount = Machines.Count;
            TotalMemory = $"{Machines.Sum(m => (long)m.Model.MemoryMiB) / 1024.0:0.#} GB";

            ScanStatus = result.Errors.Count == 0
                ? L.F("{0} sanal makine bulundu", Machines.Count)
                : L.F("{0} sanal makine bulundu · {1} okuma sorunu (ayrıntı için üzerine gelin)", Machines.Count, result.Errors.Count);

            ScanErrors = result.Errors.Count == 0
                ? null
                : string.Join(Environment.NewLine, result.Errors);

            // Düzenli taramada yalnızca değişiklik yazılır.
            string summary = ScanStatus + ScanErrors;

            if (summary != lastScanSummary)
            {
                lastScanSummary = summary;
                log.Info(L.T("Tarama"), ScanStatus);

                foreach (string error in result.Errors)
                    log.Warn(L.T("Tarama"), error);
            }
        }

        private void ApplyStates()
        {
            // Sorgu başarısızsa eski durum gösterilmez; her şey "Bilinmiyor" olur.
            bool ok = lastStatus is { Error: null };

            foreach (VirtualMachineViewModel machine in Machines)
            {
                VmRuntimeStatus? status = null;

                if (ok)
                    lastStatus!.ByDirectory.TryGetValue(machine.FolderPath, out status);

                machine.Apply(status);
                machine.IsPaused = machine.State == VmState.Running && paused.Contains(machine.FolderPath);
                machine.SetOperation(operations.GetValueOrDefault(machine.FolderPath));

                if (machine.State is VmState.Running or VmState.Stopped)
                {
                    if (machine.State == VmState.Stopped &&
                        lastStates.GetValueOrDefault(machine.FolderPath) == VmState.Running &&
                        !restarting.Contains(machine.FolderPath))
                    {
                        MachineStopped?.Invoke(machine.Name);
                    }

                    lastStates[machine.FolderPath] = machine.State;
                }
            }

            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            Details.Sample();

            RunningCount = ok
                ? Machines.Count(m => m.State == VmState.Running).ToString()
                : "—";

            StoppedCount = ok
                ? Machines.Count(m => m.State == VmState.Stopped).ToString()
                : "—";

            if (lastStatus != null)
            {
                InfrastructureOk = ok;
                InfrastructureStatus = ok
                    ? L.T("reims-ctl bağlantısı çalışıyor")
                    : lastStatus.Error!;
            }
        }

        // OTOMATİK YEDEK

        private readonly HashSet<string> backupFailed = new(StringComparer.OrdinalIgnoreCase);
        private bool backingUp;

        /// <summary>
        /// Süresi gelen DURMUŞ makineleri sırayla yedekler. Başarısız olan veya iptal edilen
        /// makine bu oturumda yeniden denenmez; eski yedekler silinmez.
        /// </summary>
        public async Task AutoBackupAsync(int days, string folder, DateTime now)
        {
            if (days <= 0 || folder.Length == 0 || backingUp || Create.IsRunning || Manage.IsRunning)
                return;

            // Takılı olmayan bir sürücü için her seferinde uyarı penceresi açılmaz.
            if (!System.IO.Directory.Exists(folder))
            {
                log.Warn(L.T("Otomatik yedek"), L.T("Yedek klasörü bulunamadı: ") + folder);
                return;
            }

            backingUp = true;

            try
            {
                foreach (VirtualMachineViewModel machine in Machines.ToList())
                {
                    if (machine.State != VmState.Stopped || machine.IsBusy || machine.ReimsName == null || machine.IsGuest ||
                        backupFailed.Contains(machine.FolderPath) ||
                        Manage.Backups.For(machine.FolderPath) is DateTime last && now - last < TimeSpan.FromDays(days))
                    {
                        continue;
                    }

                    // Yedek bitince liste yenilenir; makine yolu üzerinden yeniden bulunur.
                    VirtualMachineViewModel? current = Machines.FirstOrDefault(m => m.FolderPath == machine.FolderPath);

                    if (current != null && !await Manage.AutoBackupAsync(current, folder))
                        backupFailed.Add(current.FolderPath);
                }
            }
            finally
            {
                backingUp = false;
            }
        }

        // DURAKLATMA

        // reims-ctl listesi duraklatılmış makineyi de "running" bildirir; QEMU'ya ayrıca sorulur.
        private async Task ReadPausedAsync()
        {
            foreach (VirtualMachineViewModel machine in Machines.Where(m => m.State == VmState.Running).ToList())
            {
                // Yanıt alınamazsa bilinen son durum korunur.
                if (await Qmp(machine.FolderPath, "query-status", machine.Pid) is not string status)
                    continue;

                if (status.Contains("\"paused\""))
                    paused.Add(machine.FolderPath);
                else
                    paused.Remove(machine.FolderPath);
            }

            paused.RemoveWhere(path => Machines.Any(m =>
                m.State == VmState.Stopped && m.FolderPath.Equals(path, StringComparison.OrdinalIgnoreCase)));

            foreach (VirtualMachineViewModel machine in Machines)
                machine.IsPaused = machine.State == VmState.Running && paused.Contains(machine.FolderPath);

            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private async Task PauseAsync(VirtualMachineViewModel machine)
        {
            var operation = new VmOperation(L.T("Duraklatılıyor…"));
            Begin(machine.FolderPath, operation);

            try
            {
                if (await RequireStateAsync(machine.FolderPath, machine.Name, VmState.Running) == null)
                    return;

                if (await Qmp(machine.FolderPath, "stop", machine.Pid) == null)
                {
                    showWarning(L.F("{0} duraklatılamadı: makinenin denetim soketine ulaşılamıyor.", machine.Name));
                    return;
                }

                paused.Add(machine.FolderPath);
                log.Info(machine.Name, L.T("Duraklatıldı"));
            }
            finally
            {
                End(machine.FolderPath, operation);
            }
        }

        private async Task ResumeAsync(VirtualMachineViewModel machine)
        {
            var operation = new VmOperation(L.T("Devam ettiriliyor…"));
            Begin(machine.FolderPath, operation);

            try
            {
                VmRuntimeStatus? status = await RequireStateAsync(machine.FolderPath, machine.Name, VmState.Running);

                if (status == null)
                    return;

                CommandResult result = await backend.ManageAsync(
                    new[] { "resume", status.Name }, new Progress<string>(_ => { }), CancellationToken.None);

                if (!result.Success)
                {
                    showWarning(L.F("{0} devam ettirilemedi.\n\n{1}", machine.Name, result.Error));
                    return;
                }

                paused.Remove(machine.FolderPath);
                log.Info(machine.Name, L.T("Devam ettirildi"));
            }
            finally
            {
                End(machine.FolderPath, operation);
            }
        }

        // YENİ MAKİNE

        private IEnumerable<string> KnownNames() =>
            (lastStatus?.ByDirectory.Values.Select(s => s.Name) ?? Enumerable.Empty<string>())
                .Concat(Machines.Select(m => m.Name));

        private Task MachineCreatedAsync() => ScanAsync();

        // Yönetim işlemi sürerken makine kilitlidir: başlatma düğmeleri kapanır.
        private async Task<bool> RunManagedAsync(
            VirtualMachineViewModel machine, string text, bool mustBeStopped,
            Func<string, Task<bool>> action)
        {
            string path = machine.FolderPath;

            if (operations.ContainsKey(path))
                return false;

            var operation = new VmOperation(text);
            Begin(path, operation);
            log.Info(machine.Name, text);

            try
            {
                await FreshStatusAsync();

                VmRuntimeStatus? status = CurrentState(path);

                if (status == null || (mustBeStopped && status.State != VmState.Stopped))
                {
                    showWarning(
                        L.F("{0}: işlem yapılmadı. Makinenin durduğu doğrulanamadı.", machine.Name));
                    return false;
                }

                bool done = await action(status.Name);
                log.Info(machine.Name, done ? text + L.T(" tamamlandı.") : text + L.T(" yapılmadı."));
                return done;
            }
            finally
            {
                End(path, operation);
            }
        }

        // MAKİNE İŞLEMLERİ

        private RelayCommand MachineCommand(
            Func<VirtualMachineViewModel, Task> action,
            Func<VirtualMachineViewModel, bool> allowed) =>
            new(
                async p =>
                {
                    if (p is not VirtualMachineViewModel machine || !allowed(machine))
                        return;

                    try
                    {
                        await action(machine);
                    }
                    catch (Exception ex)
                    {
                        showWarning(L.F("{0}: işlem başarısız oldu.\n{1}", machine.Name, ex.Message));
                    }
                },
                p => p is VirtualMachineViewModel machine && allowed(machine));

        private async Task StartAsync(VirtualMachineViewModel machine)
        {
            double free = readHost().FreeMemoryGiB;
            double needed = machine.Model.MemoryMiB / 1024.0;

            if (free > 0 && needed > free && !confirm(
                L.F("\"{0}\" {1:0.#} GB bellek istiyor, şu an boş olan {2:0.#} GB.\n\nBaşlatma başarısız olabilir veya bilgisayar ve çalışan diğer makineler yavaşlayabilir. Yine de başlatılsın mı?", machine.Name, needed, free)))
            {
                return;
            }

            // Sanal disk kullandıkça büyür; Windows'ta yer bitince misafirin diski bozulabilir.
            double? freeDisk = HostResources.FreeDisk(machine.FolderPath);

            if (HostResources.DiskIsLow(freeDisk) && !confirm(
                L.F("\"{0}\" makinesinin bulunduğu diskte yalnızca {1:0.#} GB yer kaldı.\n\nSanal disk dolarken Windows'ta yer biterse macOS'un dosya sistemi bozulabilir. Önce yer açmanız önerilir. Yine de başlatılsın mı?", machine.Name, freeDisk)))
            {
                return;
            }

            var operation = new VmOperation(L.T("Başlatılıyor…"));
            Begin(machine.FolderPath, operation);

            try
            {
                await StartCoreAsync(machine.FolderPath, machine.Name, operation);
            }
            finally
            {
                End(machine.FolderPath, operation);
            }
        }

        private async Task ShutdownAsync(VirtualMachineViewModel machine)
        {
            if (!confirm(
                L.F("\"{0}\" makinesine kapatma isteği gönderilsin mi?\n\nGüç kesilmez; misafir sistem kapanana kadar beklenir. Misafir ekranında onay vermeniz gerekebilir.", machine.Name)))
            {
                return;
            }

            var operation = new VmOperation(L.T("Kapatma isteği gönderiliyor…"));
            Begin(machine.FolderPath, operation);

            try
            {
                await ShutdownCoreAsync(machine.FolderPath, machine.Name, operation);
            }
            finally
            {
                End(machine.FolderPath, operation);
            }
        }

        private async Task RestartAsync(VirtualMachineViewModel machine)
        {
            if (!confirm(
                L.F("\"{0}\" yeniden başlatılsın mı?\n\nÖnce misafir sistemin kapanması beklenir, sonra makine tekrar açılır.", machine.Name)))
            {
                return;
            }

            var operation = new VmOperation(L.T("Yeniden başlatma: kapatılıyor…"));
            restarting.Add(machine.FolderPath);
            Begin(machine.FolderPath, operation);

            try
            {
                if (await ShutdownCoreAsync(machine.FolderPath, machine.Name, operation))
                {
                    operation.Text = L.T("Yeniden başlatma: açılıyor…");
                    Begin(machine.FolderPath, operation);
                    await StartCoreAsync(machine.FolderPath, machine.Name, operation);
                }
            }
            finally
            {
                restarting.Remove(machine.FolderPath);
                End(machine.FolderPath, operation);
            }
        }

        private async Task ForceStopAsync(VirtualMachineViewModel machine)
        {
            if (!confirm(
                L.F("\"{0}\" makinesinin GÜCÜ KESİLSİN mi?\n\nBu, fişi çekmek gibidir: kaydedilmemiş veriler kaybolur ve misafir diskteki dosya sistemi bozulabilir. Kurulum sürüyorsa yarıda kalır.", machine.Name)))
            {
                return;
            }

            // Onay penceresi açıkken durum değişmiş olabilir.
            string path = machine.FolderPath;
            VmOperation? waiting = operations.GetValueOrDefault(path);

            if (waiting is { IsWaitingForShutdown: false })
                return;

            var operation = new VmOperation(L.T("Güç kesiliyor…"));
            Begin(path, operation);
            waiting?.Cancellation.Cancel();

            try
            {
                VmRuntimeStatus? status = await RequireStateAsync(path, machine.Name, VmState.Running);

                if (status == null)
                    return;

                CommandResult result = await backend.RunAsync(
                    VmAction.ForceStop, status.Name, CancellationToken.None);

                if (!result.Success)
                    showWarning(L.F("{0} kapatılamadı.\n\n{1}", machine.Name, result.Error));

                await FreshStatusAsync();
            }
            finally
            {
                End(path, operation);
            }
        }

        // QEMU'nun komut dökümü yerine neden ve yapılacak iş gösterilir; döküm ayrıntılarda kalır.
        private void ReportStartFailure(string name, string error)
        {
            string explanation = FailureAdvisor.Explain(error) ?? L.T(
                "Neden tanınamadı. Ayrıntılar'dan tam çıktıya bakabilir, Günlükler → Hata Raporu Hazırla ile bildirebilirsiniz.");
            string message = L.F("{0} başlatılamadı.\n\n{1}", name, explanation);

            if (ShowFailure == null)
            {
                showWarning(message + "\n\n" + error);
                return;
            }

            log.Warn(L.T("Uyarı"), message);
            ShowFailure(message, error);
        }

        private async Task StartCoreAsync(string path, string name, VmOperation operation)
        {
            VmRuntimeStatus? status = await RequireStateAsync(path, name, VmState.Stopped);

            if (status == null)
                return;

            // Açılamayacağı belliyse QEMU hiç çalıştırılmaz.
            if (!HypervisorReady())
            {
                showWarning(L.F("{0} başlatılamadı.\n\n{1}", name, FailureAdvisor.NoVirtualization));
                return;
            }

            CommandResult result = await backend.RunAsync(
                VmAction.Start, status.Name, CancellationToken.None);

            await FreshStatusAsync();

            if (!result.Success)
            {
                ReportStartFailure(name, result.Error ?? "");
            }
            else if (CurrentState(path)?.State != VmState.Running)
            {
                showWarning(
                    L.F("{0}: başlatma komutu tamamlandı ama makine çalışıyor görünmüyor.\n\nAyrıntı için: reims-ctl logs {1}", name, status.Name));
            }
            else if (CurrentState(path)?.Pid is int pid)
            {
                // Başlatma işlemi pencere denetimini beklemez.
                if (checkWindow != null)
                    _ = ReportWindowAsync(name, pid);

                MachineStarted?.Invoke(path, pid);
            }
        }

        private async Task ReportWindowAsync(string name, int pid)
        {
            if (await checkWindow!(pid) is string problem)
                showWarning($"{name}: {problem}");
        }

        /// <returns>Makinenin durduğu doğrulandıysa true.</returns>
        private async Task<bool> ShutdownCoreAsync(string path, string name, VmOperation operation)
        {
            VmRuntimeStatus? status = await RequireStateAsync(path, name, VmState.Running);

            if (status == null)
                return false;

            CancellationToken cancellation = operation.Cancellation.Token;

            if (cancellation.IsCancellationRequested)
                return false;

            operation.IsWaitingForShutdown = true;
            operation.Text = L.T("Misafirin kapanması bekleniyor…");
            Begin(path, operation);

            CommandResult result;

            try
            {
                result = await backend.RunAsync(VmAction.Shutdown, status.Name, cancellation);
            }
            catch (OperationCanceledException)
            {
                // Kullanıcı beklemeyi bıraktı veya güç kesmeyi seçti.
                return false;
            }
            finally
            {
                operation.IsWaitingForShutdown = false;
            }

            await FreshStatusAsync();

            if (cancellation.IsCancellationRequested)
                return false;

            if (!result.Success)
            {
                showWarning(L.F("{0} kapatılamadı.\n\n{1}", name, result.Error));
                return false;
            }

            return CurrentState(path)?.State == VmState.Stopped;
        }

        // İşlemden hemen önce durum yeniden sorgulanır.
        private async Task<VmRuntimeStatus?> RequireStateAsync(
            string path, string name, VmState required)
        {
            await FreshStatusAsync();

            VmRuntimeStatus? status = CurrentState(path);

            if (status?.State == required)
                return status;

            showWarning(
                L.F("{0}: işlem yapılmadı. Makine beklenen durumda değil veya durumu doğrulanamadı.", name) +
                (lastStatus?.Error is string error ? "\n\n" + error : ""));

            return null;
        }

        private async Task FreshStatusAsync()
        {
            // Önceden başlamış sorgu eski bilgi taşıyabilir; bitince yenisini al.
            if (statusRefresh is { IsCompleted: false } running)
                await running;

            await RefreshStatesAsync();
        }

        private VmRuntimeStatus? CurrentState(string path) =>
            lastStatus is { Error: null } &&
            lastStatus.ByDirectory.TryGetValue(path, out VmRuntimeStatus? status)
                ? status
                : null;

        private void Begin(string path, VmOperation operation)
        {
            operations[path] = operation;
            ApplyStates();
        }

        private void End(string path, VmOperation operation)
        {
            // Yerini başka bir işlem aldıysa ona dokunma.
            if (operations.GetValueOrDefault(path) == operation)
            {
                operations.Remove(path);
                ApplyStates();
            }
        }

        private void AddLocation()
        {
            string? folder = pickFolder();

            if (folder == null)
                return;

            locations.Add(folder);

            try
            {
                locations.Save();
            }
            catch (Exception ex)
            {
                showWarning(L.T("Konumlar kaydedilemedi:\n") + ex.Message);
            }

            _ = ScanAsync();
        }
    }
}
