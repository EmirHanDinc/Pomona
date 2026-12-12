using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;
using Pomona.Services;

namespace Pomona.ViewModels
{
    public sealed record ManageOptions(
        string QemuImg, Func<string, string?> PickFolder, bool CustomVmDirectory = false,
        Func<PerfHost>? PerfProbe = null, Func<Task<string?>>? ListGpus = null, Action? OpenDisplaySettings = null,
        PerformanceStore? Reports = null, Func<int, PerfSample?>? Sample = null,
        BackupHistory? Backups = null, Func<string, string, string>? CreateShortcut = null);

    /// <summary>
    /// Makineyi kilitleyip durumunu yeniden doğrulayan, sonra işi çalıştıran köprü.
    /// İş, reims-ctl'in bildirdiği adı alır.
    /// </summary>
    public delegate Task<bool> ManagedRun(
        VirtualMachineViewModel machine, string text, bool mustBeStopped,
        Func<string, Task<bool>> action);

    public partial class ManageViewModel : ViewModelBase
    {
        private static readonly string Working = L.T("Çalışıyor…");

        private readonly IVmBackend backend;
        private readonly SnapshotTool snapshotTool;
        private readonly string vmDirectory;
        private readonly bool customDirectory;
        private readonly Func<string, string?> pickFolder;
        private readonly Func<string?> pickInstaller;
        private readonly Action<string> showWarning;
        private readonly Func<string, bool> confirm;
        private readonly Func<IEnumerable<string>> existingNames;
        private readonly Func<IReadOnlyList<VirtualMachineViewModel>> machines;
        private readonly ManagedRun run;
        private readonly Func<Task> rescan;

        private VirtualMachineViewModel? machine;
        private CancellationTokenSource? cancellation;

        private bool isRunning;
        private string status = "";

        private int cpus;
        private int memoryMiB;
        private string graphics = "";
        private string resolution = "";
        private bool audio;
        private bool network;
        private int displays = 1;
        private bool lan;
        private bool borderless;
        private string stopTimeout = "90";
        private string sshPort = "";

        private string cloneName = "";
        private string cloneParent = "";
        private string snapshotName = "";
        private string deleteConfirmation = "";
        private IReadOnlyList<SnapshotInfo> snapshots = Array.Empty<SnapshotInfo>();
        private SnapshotInfo? selectedSnapshot;
        private string diskSize = "";

        private bool showRestore;
        private string restoreSource = "";
        private string restoreName = "";

        public ManageViewModel(
            IVmBackend backend,
            ManageOptions options,
            string vmDirectory,
            Func<string?> pickInstaller,
            Action<string> showWarning,
            Func<string, bool> confirm,
            Func<IEnumerable<string>> existingNames,
            Func<IReadOnlyList<VirtualMachineViewModel>> machines,
            ManagedRun run,
            Func<Task> rescan)
        {
            this.backend = backend;
            snapshotTool = new SnapshotTool(options.QemuImg);
            pickFolder = options.PickFolder;
            Backups = options.Backups ?? new BackupHistory();
            customDirectory = options.CustomVmDirectory;
            this.vmDirectory = vmDirectory;
            this.pickInstaller = pickInstaller;
            this.showWarning = showWarning;
            this.confirm = confirm;
            this.existingNames = existingNames;
            this.machines = machines;
            this.run = run;
            this.rescan = rescan;
            InitializePerformance(options);

            SaveCommand = Command(SaveAsync, () => CanModify && WantedSshPort != null && WantedStopTimeout != null);
            UpdateOpenCoreCommand = Command(UpdateOpenCoreAsync, () => CanModify);
            EjectCommand = Command(EjectAsync, () => IsManaged && HasInstaller);
            InsertCommand = Command(InsertAsync, () => IsManaged);
            BackupCommand = Command(BackupAsync, () => CanModify);
            CloneCommand = Command(CloneAsync, () => CanModify && CloneProblem == null);
            ListSnapshotsCommand = Command(LoadSnapshotsAsync, () => CanModify);
            CreateSnapshotCommand = Command(
                () => SnapshotAsync(SnapshotAction.Create, SnapshotName),
                () => CanModify && VmNames.IsValid(SnapshotName));
            ApplySnapshotCommand = Command(
                () => SnapshotAsync(SnapshotAction.Apply, SelectedSnapshot!.Name),
                () => CanModify && SelectedSnapshot != null);
            DeleteSnapshotCommand = Command(
                () => SnapshotAsync(SnapshotAction.Delete, SelectedSnapshot!.Name),
                () => CanModify && SelectedSnapshot != null);
            CheckDiskCommand = Command(CheckDiskAsync, () => CanModify);
            GrowDiskCommand = Command(GrowDiskAsync, () => CanModify && NewDiskSize != null);
            UnregisterCommand = Command(UnregisterAsync, () => CanModify);
            DeleteCommand = Command(
                DeleteAsync,
                () => CanModify && DeleteConfirmation == machine!.ReimsName);
            RestoreCommand = Command(RestoreAsync, () => !IsRunning && RestoreProblem == null);

            ShortcutCommand = new RelayCommand(_ =>
            {
                try
                {
                    options.CreateShortcut!(machine!.Name, machine.FolderPath);
                    Status = L.F("\"{0}\" için masaüstü kısayolu oluşturuldu.", machine.Name);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException or InvalidOperationException
                        or System.Runtime.InteropServices.COMException)
                {
                    showWarning(L.T("Kısayol oluşturulamadı:\n") + ex.Message);
                }
            }, _ => machine != null && options.CreateShortcut != null);

            PickCloneParentCommand = new RelayCommand(_ =>
            {
                if (pickFolder(L.T("Klonun oluşturulacağı klasörü seç")) is string folder)
                    CloneParent = folder;
            });

            PickRestoreSourceCommand = new RelayCommand(_ =>
            {
                if (pickFolder(L.T("Yedek veya makine klasörünü seç")) is string folder)
                    RestoreSource = folder;
            });

            ToggleRestoreCommand = new RelayCommand(_ =>
            {
                // Başka bir işlemin sonuç mesajı bu panelde kalmasın.
                if (!IsRunning)
                    Status = "";

                ShowRestore = !ShowRestore;
            });

            // Yalnızca kopyalayan işlemler iptal edilebilir.
            CancelCommand = new RelayCommand(
                _ => cancellation?.Cancel(), _ => cancellation != null);
        }

        public RelayCommand SaveCommand { get; }
        public RelayCommand ShortcutCommand { get; }
        public RelayCommand EjectCommand { get; }
        public RelayCommand InsertCommand { get; }
        public RelayCommand BackupCommand { get; }
        public RelayCommand CloneCommand { get; }
        public RelayCommand ListSnapshotsCommand { get; }
        public RelayCommand CreateSnapshotCommand { get; }
        public RelayCommand ApplySnapshotCommand { get; }
        public RelayCommand DeleteSnapshotCommand { get; }
        public RelayCommand CheckDiskCommand { get; }
        public RelayCommand UpdateOpenCoreCommand { get; }
        public RelayCommand GrowDiskCommand { get; }
        public RelayCommand UnregisterCommand { get; }
        public RelayCommand DeleteCommand { get; }
        public RelayCommand RestoreCommand { get; }
        public RelayCommand PickCloneParentCommand { get; }
        public RelayCommand PickRestoreSourceCommand { get; }
        public RelayCommand ToggleRestoreCommand { get; }
        public RelayCommand CancelCommand { get; }

        /// <summary>Pomona ile alınan son yedeklerin tarihleri.</summary>
        public BackupHistory Backups { get; }

        public string? BackupReminder => machine?.BackupReminder;

        // DURUM

        public bool IsGuest => machine?.IsGuest == true;
        public bool IsMac => !IsGuest;

        private bool IsManaged =>
            !IsRunning && machine is { ReimsName: not null, IsBusy: false } &&
            machine.State is VmState.Running or VmState.Stopped;

        private bool CanModify => IsManaged && machine!.State == VmState.Stopped;

        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                if (Set(ref isRunning, value))
                    Requery();
            }
        }

        public string Status
        {
            get => status;
            private set => Set(ref status, value);
        }

        // AYARLAR

        public IReadOnlyList<int> CpuChoices { get; private set; } = Array.Empty<int>();
        public IReadOnlyList<int> MemoryChoices { get; private set; } = Array.Empty<int>();
        public IReadOnlyList<string> GraphicsChoices { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<string> ResolutionChoices { get; private set; } = Array.Empty<string>();

        public int Cpus { get => cpus; set => Set(ref cpus, value); }
        public int MemoryMiB { get => memoryMiB; set => Set(ref memoryMiB, value); }
        public string Graphics { get => graphics; set => Set(ref graphics, value); }
        public string Resolution { get => resolution; set => Set(ref resolution, value); }
        public bool Audio { get => audio; set => Set(ref audio, value); }
        public bool Network { get => network; set => Set(ref network, value); }
        public bool Lan { get => lan; set => Set(ref lan, value); }
        public IReadOnlyList<int> DisplayChoices { get; } = new[] { 1, 2, 3, 4 };
        public int Displays { get => displays; set => Set(ref displays, value); }
        public string SshPort { get => sshPort; set => Change(ref sshPort, value); }
        public bool Borderless { get => borderless; set => Set(ref borderless, value); }
        public string StopTimeout { get => stopTimeout; set => Change(ref stopTimeout, value); }

        // 0: kapanana kadar bekler; yalnızca zorla durdurma kapatır.
        private int? WantedStopTimeout =>
            int.TryParse(StopTimeout.Trim(), out int seconds) && seconds is >= 0 and <= 3600 ? seconds : null;

        // Boş veya 0: yönlendirme yok.
        private int? WantedSshPort =>
            SshPort.Trim().Length == 0 ? 0
            : int.TryParse(SshPort.Trim(), out int port) && port is >= 0 and <= 65535 ? port : null;

        private string Installer =>
            machine?.Model.Settings.GetValueOrDefault("q35.installer", "") ?? "";

        private bool HasInstaller => Installer.Length > 0;

        public string InstallerText => HasInstaller ? Installer : L.T("Takılı installer yok.");

        // KLON

        public string CloneName
        {
            get => cloneName;
            set => Change(ref cloneName, value, nameof(CloneProblem));
        }

        public string CloneParent
        {
            get => cloneParent;
            set => Change(ref cloneParent, value, nameof(CloneProblem));
        }

        public string? CloneProblem =>
            CloneName.Length == 0
                ? L.T("Klon için ad yazın.")
                : VmNames.Problem(CloneName, existingNames(), CloneTarget);

        private string CloneTarget =>
            Path.Combine(CloneParent.Length == 0 ? vmDirectory : CloneParent, CloneName);

        // ANLIK GÖRÜNTÜ

        public string SnapshotName
        {
            get => snapshotName;
            set => Change(ref snapshotName, value);
        }

        public IReadOnlyList<SnapshotInfo> Snapshots
        {
            get => snapshots;
            private set => Set(ref snapshots, value);
        }

        public SnapshotInfo? SelectedSnapshot
        {
            get => selectedSnapshot;
            set => Change(ref selectedSnapshot, value);
        }

        // DİSK BÜYÜTME

        private const int LargestDiskGb = 2048;

        public string DiskSize
        {
            get => diskSize;
            set => Change(ref diskSize, value);
        }

        private int? NewDiskSize =>
            int.TryParse(DiskSize.Trim(), out int size) && size is > 0 and <= LargestDiskGb ? size : null;

        // SİLME

        public string DeleteConfirmation
        {
            get => deleteConfirmation;
            set => Change(ref deleteConfirmation, value);
        }

        // GERİ YÜKLEME

        public bool ShowRestore
        {
            get => showRestore;
            set => Set(ref showRestore, value);
        }

        public string RestoreSource
        {
            get => restoreSource;
            set => Change(ref restoreSource, value, nameof(RestoreProblem));
        }

        public string RestoreName
        {
            get => restoreName;
            set => Change(ref restoreName, value, nameof(RestoreProblem));
        }

        public string? RestoreProblem
        {
            get
            {
                if (RestoreSource.Length == 0)
                    return L.T("Yedek klasörünü seçin.");

                if (!File.Exists(Path.Combine(RestoreSource, "vm.toml")))
                    return L.T("Seçilen klasörde vm.toml yok.");

                return VmNames.Problem(
                    RestoreName, existingNames(), Path.Combine(vmDirectory, RestoreName));
            }
        }

        /// <summary>Seçili makine değiştiğinde veya yeniden tarandığında çağrılır.</summary>
        public void Show(VirtualMachineViewModel? value)
        {
            bool sameFolder = machine != null && value != null &&
                machine.FolderPath.Equals(value.FolderPath, StringComparison.OrdinalIgnoreCase);

            // Dosya dışarıdan değiştiyse form eski değerleri geri yazmasın.
            bool changedOutside = sameFolder &&
                VmSettings.From(machine!.Model) != VmSettings.From(value!.Model);

            machine = value;

            if (!sameFolder)
            {
                CloneName = "";
                CloneParent = "";
                SnapshotName = "";
                DeleteConfirmation = "";
                DiskSize = "";
                Snapshots = Array.Empty<SnapshotInfo>();
                SelectedSnapshot = null;

                if (!IsRunning)
                    Status = "";
            }

            if (!sameFolder || changedOutside)
                LoadSettings();

            OnPropertyChanged(nameof(IsGuest));
            OnPropertyChanged(nameof(IsMac));
            OnPropertyChanged(nameof(InstallerText));
            OnPropertyChanged(nameof(BackupReminder));
            RefreshPerformance();
            Requery();
        }

        private void LoadSettings()
        {
            VirtualMachine? model = machine?.Model;

            if (model == null)
                return;

            // Mevcut değer listede yoksa eklenir; kendiliğinden değişmez.
            CpuChoices = Enumerable.Range(1, Environment.ProcessorCount)
                .Append(model.CPUs).Where(c => c > 0).Distinct().Order().ToArray();
            MemoryChoices = new[] { 4, 6, 8, 12, 16, 24, 32 }.Select(g => g * 1024)
                .Append(model.MemoryMiB).Where(m => m > 0).Distinct().Order().ToArray();
            GraphicsChoices = new[] { "reims-vgpu", "vmware-svga", model.Graphics }
                .Where(g => g.Length > 0).Distinct().ToArray();
            ResolutionChoices = new[]
                    { "1280x720", "1600x900", "1920x1080", "2560x1440", model.Resolution }
                .Where(r => r.Length > 0).Distinct().ToArray();

            OnPropertyChanged(nameof(CpuChoices));
            OnPropertyChanged(nameof(MemoryChoices));
            OnPropertyChanged(nameof(GraphicsChoices));
            OnPropertyChanged(nameof(ResolutionChoices));

            Cpus = model.CPUs;
            MemoryMiB = model.MemoryMiB;
            Graphics = model.Graphics;
            Resolution = model.Resolution;
            Audio = model.AudioEnabled;
            Network = model.NetworkEnabled;
            VmSettings loaded = VmSettings.From(model);
            Displays = loaded.Displays;
            Lan = loaded.Lan;
            SshPort = loaded.SshPort > 0 ? loaded.SshPort.ToString() : "";
            Borderless = loaded.Borderless;
            StopTimeout = loaded.StopTimeout.ToString();
            OnPropertyChanged(nameof(InstallerText));
        }

        // İŞLEMLER

        private async Task SaveAsync()
        {
            VirtualMachineViewModel target = machine!;
            // VMware SVGA tek ekranlıdır; ekran sayısı o zaman değiştirilmez.
            var wanted = new VmSettings(Cpus, MemoryMiB, Graphics, Resolution, Audio, Network,
                Graphics == "vmware-svga" ? VmSettings.From(target.Model).Displays : Displays,
                WantedSshPort!.Value, Lan, Borderless, WantedStopTimeout!.Value);
            VmSettings current = VmSettings.From(target.Model);

            string? extraArgs = wanted.Lan == current.Lan ? null : MachineLan.Quote(MachineLan.Arguments(
                target.Model.ExtraArgs, target.Model.Settings.GetValueOrDefault("network.mac") ?? "", wanted.Lan));

            if (ManageCommands.Set(target.ReimsName!, current, wanted, extraArgs) == null)
            {
                Status = L.T("Değişiklik yok.");
                return;
            }

            string note = wanted.Graphics != current.Graphics
                ? L.T("\n\nGrafik değişince reims-ctl OpenCore imajını yeniden oluşturur.")
                : "";

            if (!confirm(L.F("\"{0}\" ayarları değiştirilsin mi?{1}", target.Name, note)))
                return;

            await ReimsAsync(target, L.T("Ayarlar kaydediliyor…"), true,
                name => ManageCommands.Set(name, current, wanted, extraArgs)!,
                L.T("Ayarlar kaydedildi; sonraki başlatmada geçerli olur."));
        }

        private async Task UpdateOpenCoreAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (!confirm(L.F("\"{0}\" makinesinin OpenCore imajı yenilensin mi?\n\nAynı Mac kimliği korunur; sanal disk dokunulmaz. Yalnızca küçük OpenCore imajı yeniden yapılır. Kendi hazırladığınız bir imaj varsa bunu yapmayın.", target.Name)))
                return;

            await ReimsAsync(target, L.T("OpenCore yenileniyor…"), true,
                ManageCommands.UpdateOpenCore, L.T("OpenCore imajı yenilendi."));
        }

        private async Task EjectAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (!confirm(
                L.F("\"{0}\" makinesinden installer çıkarılsın mı?\n\nmacOS kurulumu henüz bitmediyse çıkarmayın. Installer dosyası silinmez.", target.Name)))
            {
                return;
            }

            await ReimsAsync(target, L.T("Installer çıkarılıyor…"), false,
                ManageCommands.Eject, L.T("Installer çıkarıldı."));
        }

        private async Task InsertAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (pickInstaller() is not string installer ||
                !confirm(L.F("\"{0}\" makinesine sonraki başlatma için takılsın mı?\n\n{1}", target.Name, installer)))
            {
                return;
            }

            await ReimsAsync(target, L.T("Installer takılıyor…"), false,
                name => ManageCommands.Insert(name, installer), L.T("Installer takıldı."));
        }

        private async Task BackupAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (pickFolder(L.T("Yedeğin kaydedileceği klasörü seç")) is not string destination ||
                !confirm(
                    L.F("\"{0}\" yedeklensin mi?\n\nHedef: {1}\n\nKopyalama bitene kadar makineyi başka bir araçtan başlatmayın.", target.Name, destination)))
            {
                return;
            }

            await LongAsync(() => run(target, L.T("Yedekleniyor…"), true, async _ =>
            {
                string folder = await VmBackup.CopyAsync(
                    target.Model, destination, Report(), cancellation!.Token);

                Backups.Remember(target.FolderPath, DateTime.Now);
                target.LastBackup = DateTime.Now;
                OnPropertyChanged(nameof(BackupReminder));
                Status = L.T("Yedek hazır: ") + folder;
                return true;
            }), cancellable: true);
        }

        /// <summary>Onay sormadan yedekler; makine yine kilitlenir ve durduğu doğrulanır.</summary>
        public async Task<bool> AutoBackupAsync(VirtualMachineViewModel target, string destination)
        {
            if (IsRunning)
                return false;

            bool done = false;

            await LongAsync(() => run(target, L.T("Otomatik yedek alınıyor…"), true, async _ =>
            {
                string folder = await VmBackup.CopyAsync(
                    target.Model, destination, Report(), cancellation!.Token);

                Backups.Remember(target.FolderPath, DateTime.Now);
                target.LastBackup = DateTime.Now;
                OnPropertyChanged(nameof(BackupReminder));
                Status = L.T("Yedek hazır: ") + folder;
                return done = true;
            }), cancellable: true);

            return done;
        }

        private async Task CloneAsync()
        {
            VirtualMachineViewModel target = machine!;
            string name = CloneName;
            string? directory = CloneParent.Length > 0 ? Path.Combine(CloneParent, name)
                : customDirectory ? Path.Combine(vmDirectory, name) : null;
            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            if (target.Model.Disk.Length == 0 || !File.Exists(disk))
            {
                showWarning(L.T("Makinenin disk dosyası bulunamadı."));
                return;
            }

            if (!confirm(
                L.F("\"{0}\" diski kopyalanarak \"{1}\" oluşturulsun mu?\n\nKlasör: {2}\n\nKlon yeni bir Mac kimliği alır; içinde macOS kuruluysa ilk açılışta Kurulum Yardımcısı çalışır.", target.Name, name, directory ?? Path.Combine(vmDirectory, name))))
            {
                return;
            }

            string[] arguments = ManageCommands.CreateFromDisk(
                name, disk, VmSettings.From(target.Model), directory: directory);

            await LongAsync(() => run(target, L.T("Klonlanıyor…"), true, async _ =>
            {
                if (!await ExecuteAsync(arguments))
                    return false;

                Status = L.F("\"{0}\" oluşturuldu.", name);
                CloneName = "";
                return true;
            }), cancellable: true);
        }

        private async Task RestoreAsync()
        {
            string source = RestoreSource;
            string name = RestoreName;
            VirtualMachine backup = VirtualMachine.FromFolder(source);
            string disk = Path.Combine(source, backup.Disk);

            if (backup.Disk.Length == 0 || !File.Exists(disk))
            {
                showWarning(L.T("Yedekte disk dosyası bulunamadı."));
                return;
            }

            string opencore = Path.Combine(
                source, backup.Settings.GetValueOrDefault("q35.opencore", ""));
            bool keepIdentity = File.Exists(opencore);

            if (!confirm(
                L.F("Bu klasörden \"{0}\" adlı yeni bir makine oluşturulsun mu?\n\n{1}\n\nDosyalar kopyalanır; kaynak ve mevcut makineler değişmez.", name, source) +
                (keepIdentity
                    ? L.T("\nAynı Mac kimliği korunur: aslı hâlâ duruyorsa ikisini aynı anda çalıştırmayın.")
                    : L.T("\nOpenCore imajı bulunamadı; makine yeni bir Mac kimliği alır."))))
            {
                return;
            }

            string[] arguments = ManageCommands.CreateFromDisk(
                name, disk, VmSettings.From(backup),
                keepIdentity ? opencore : null,
                keepIdentity ? backup.Settings.GetValueOrDefault("network.mac") : null,
                customDirectory ? Path.Combine(vmDirectory, name) : null);

            async Task<bool> Create()
            {
                // Listesi olan yedek, kopyalanmadan önce karşılaştırılır.
                IReadOnlyList<string>? changed =
                    await VmBackup.VerifyAsync(source, Report(), cancellation!.Token);

                if (changed is { Count: > 0 } && !confirm(
                    L.F("Bu yedekteki şu dosyalar yedek alındığı andakiyle AYNI DEĞİL:\n{0}\n\nDosyalar bozulmuş veya sonradan değiştirilmiş olabilir. Yine de geri yüklensin mi?", string.Join("\n", changed))))
                {
                    return false;
                }

                if (!await ExecuteAsync(arguments))
                    return false;

                Status = L.F("\"{0}\" geri yüklendi.", name);
                RestoreName = "";
                return true;
            }

            // Kaynak kayıtlı bir makineyse kilitlenir ve durmuş olmalıdır.
            VirtualMachineViewModel? known = machines().FirstOrDefault(m =>
                m.ReimsName != null && VmBackup.IsInside(source, m.FolderPath));

            await LongAsync(
                () => known != null ? run(known, L.T("Kopyalanıyor…"), true, _ => Create()) : Create(),
                cancellable: true);
        }

        private async Task LoadSnapshotsAsync()
        {
            VirtualMachineViewModel target = machine!;

            await run(target, L.T("Anlık görüntüler okunuyor…"), true, async _ =>
            {
                await ReadSnapshotsAsync(target);
                return true;
            });
        }

        private async Task SnapshotAsync(SnapshotAction action, string name)
        {
            VirtualMachineViewModel target = machine!;

            if (target.Model.Settings.GetValueOrDefault(".disk_format", "qcow2") != "qcow2")
            {
                showWarning(L.T("Anlık görüntü yalnızca qcow2 disklerde desteklenir."));
                return;
            }

            string question = action switch
            {
                SnapshotAction.Create => L.F("\"{0}\" anlık görüntüsü alınsın mı?", name),
                SnapshotAction.Apply =>
                    L.F("Disk \"{0}\" anlık görüntüsüne DÖNDÜRÜLSÜN mü?\n\nO tarihten sonra diske yazılan her şey kaybolur.", name),
                _ => L.F("\"{0}\" anlık görüntüsü KALICI OLARAK silinsin mi?", name)
            };

            if (!confirm(question))
                return;

            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            await LongAsync(() => run(target, L.T("Anlık görüntü işleniyor…"), true, async _ =>
            {
                // Aynı adlı iki görüntü, hangisinin kullanılacağını belirsizleştirir.
                if (action == SnapshotAction.Create &&
                    (await snapshotTool.ListAsync(disk)).Any(s => s.Name == name))
                {
                    showWarning(L.T("Bu adda bir anlık görüntü zaten var."));
                    return false;
                }

                await snapshotTool.ChangeAsync(action, disk, name);
                await ReadSnapshotsAsync(target);

                Status = L.T("Anlık görüntü işlemi tamamlandı.");
                SnapshotName = "";
                return true;
            }), cancellable: false);
        }

        private async Task CheckDiskAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (target.Model.Settings.GetValueOrDefault(".disk_format", "qcow2") != "qcow2")
            {
                showWarning(L.T("Disk denetimi yalnızca qcow2 disklerde desteklenir."));
                return;
            }

            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            await LongAsync(() => run(target, L.T("Disk denetleniyor…"), true, async _ =>
            {
                DiskCheck check = await snapshotTool.CheckAsync(disk);

                if (check.Corruptions > 0)
                {
                    Status = L.T("Diskte bozulma bulundu.");
                    showWarning(L.F("{0}: diskte {1} bozulma bulundu. Hiçbir şey değiştirilmedi.\n\nMakineyi başlatmadan önce klasörünün yedeğini alın; sağlam bir yedeğiniz veya anlık görüntünüz varsa ona dönmeyi düşünün.", target.Name, check.Corruptions));
                }
                else
                {
                    Status = check.Leaks > 0
                        ? L.F("Disk sağlam; {0} kullanılmayan küme yer kaplıyor (veri kaybı yok).", check.Leaks)
                        : L.T("Disk sağlam: hata bulunmadı.");
                }

                return true;
            }), cancellable: false);
        }

        private async Task GrowDiskAsync()
        {
            VirtualMachineViewModel target = machine!;
            int wanted = NewDiskSize!.Value;

            if (target.Model.Settings.GetValueOrDefault(".disk_format", "qcow2") != "qcow2")
            {
                showWarning(L.T("Disk büyütme yalnızca qcow2 disklerde desteklenir."));
                return;
            }

            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            await LongAsync(() => run(target, L.T("Disk büyütülüyor…"), true, async _ =>
            {
                double current = await snapshotTool.VirtualSizeAsync(disk) / (1024.0 * 1024 * 1024);

                if (wanted <= current)
                {
                    showWarning(L.F("Disk şu an {0:0.#} GB; yalnızca daha büyük bir boyut yazılabilir.", current));
                    return false;
                }

                if (!confirm(L.F("\"{0}\" diski {1:0.#} GB'tan {2} GB'a büyütülsün mü?\n\nDisk sonradan küçültülemez. Önce yedek almanız önerilir. Yeni alanı kullanmak için macOS içinde bölümü de genişletmeniz gerekir.", target.Name, current, wanted)))
                    return false;

                await snapshotTool.GrowAsync(disk, wanted);

                Status = L.F("Disk {0} GB oldu. Şimdi macOS içinde bölümü genişletin.", wanted);
                DiskSize = "";
                return true;
            }), cancellable: false);
        }

        private async Task ReadSnapshotsAsync(VirtualMachineViewModel target)
        {
            IReadOnlyList<SnapshotInfo> list = await snapshotTool.ListAsync(
                Path.Combine(target.FolderPath, target.Model.Disk));

            // Bu arada başka bir makine seçilmiş olabilir.
            if (machine?.FolderPath != target.FolderPath)
                return;

            Snapshots = list;
            SelectedSnapshot = null;
            Status = list.Count == 0 ? L.T("Anlık görüntü yok.") : L.F("{0} anlık görüntü.", list.Count);
        }

        private async Task UnregisterAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (!confirm(
                L.F("\"{0}\" reims-ctl listesinden kaldırılsın mı?\n\nDisk ve diğer dosyalar silinmez:\n{1}\n\nreims-ctl'de yeniden kaydetme komutu yoktur. Tekrar kullanmak için \"Yedekten Geri Yükle\" ile bu klasörden bir kopya oluşturmanız gerekir.", target.Name, target.FolderPath)))
            {
                return;
            }

            await ReimsAsync(target, L.T("Listeden kaldırılıyor…"), true,
                ManageCommands.Unregister, L.T("Listeden kaldırıldı; dosyalar yerinde duruyor."));
        }

        private async Task DeleteAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (DeleteBlocker(target) is string blocker)
            {
                showWarning(blocker);
                return;
            }

            if (!confirm(
                L.F("\"{0}\" ve TÜM DOSYALARI KALICI OLARAK silinsin mi?\n\n{1}\n\nSanal disk, içindeki işletim sistemi ve veriler geri getirilemez.", target.Name, target.FolderPath)))
            {
                return;
            }

            DeleteConfirmation = "";

            await ReimsAsync(target, L.T("Siliniyor…"), true,
                ManageCommands.DeleteWithFiles, L.T("Makine ve dosyaları silindi."));
        }

        private string? DeleteBlocker(VirtualMachineViewModel target)
        {
            if (Path.GetFileName(target.FolderPath)
                .Contains("backup", StringComparison.OrdinalIgnoreCase))
            {
                return L.T("Yedek klasörleri uygulamadan silinmez.");
            }

            foreach (VirtualMachineViewModel other in machines())
            {
                if (other.FolderPath.Equals(target.FolderPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool uses = new[] { ".disk", "q35.installer", "q35.opencore" }
                    .Select(key => other.Model.Settings.GetValueOrDefault(key, ""))
                    .Any(value => value.Length > 0 && VmBackup.IsInside(
                        Path.Combine(other.FolderPath, value), target.FolderPath));

                if (uses || VmBackup.IsInside(other.FolderPath, target.FolderPath))
                    return L.F("\"{0}\" bu klasördeki dosyaları kullanıyor; silinmedi.", other.Name);
            }

            return null;
        }

        // YARDIMCILAR

        private Task ReimsAsync(
            VirtualMachineViewModel target, string text, bool mustBeStopped,
            Func<string, string[]> arguments, string done) =>
            LongAsync(() => run(target, text, mustBeStopped, async name =>
            {
                if (!await ExecuteAsync(arguments(name)))
                    return false;

                Status = done;
                return true;
            }), cancellable: false);

        private async Task<bool> ExecuteAsync(string[] arguments)
        {
            CommandResult result = await backend.ManageAsync(
                arguments, Report(), cancellation?.Token ?? CancellationToken.None);

            if (!result.Success)
            {
                Status = L.T("İşlem başarısız oldu.");
                showWarning(result.Error ?? Status);
            }

            return result.Success;
        }

        private async Task LongAsync(Func<Task<bool>> work, bool cancellable)
        {
            cancellation = cancellable ? new CancellationTokenSource() : null;
            Status = Working;
            IsRunning = true;

            bool changed = false;

            try
            {
                changed = await work();

                if (!changed && Status == Working)
                    Status = L.T("İşlem yapılmadı.");
            }
            catch (OperationCanceledException)
            {
                Status = L.T("İptal edildi. reims-ctl yarım bir klasör bırakmış olabilir; otomatik silinmedi.");
            }
            catch (Exception ex)
            {
                Status = L.T("İşlem başarısız oldu.");
                showWarning(L.T("İşlem başarısız oldu:\n") + ex.Message);
            }
            finally
            {
                cancellation?.Dispose();
                cancellation = null;
                IsRunning = false;
            }

            if (changed)
            {
                await rescan();
                LoadSettings();
                Requery();
            }
        }

        private IProgress<string> Report() => new Progress<string>(line =>
        {
            // Geç gelen satır, sonuç mesajının üzerine yazmasın.
            if (IsRunning && !line.EndsWith(": done", StringComparison.Ordinal))
                Status = line;
        });

        private RelayCommand Command(Func<Task> action, Func<bool> allowed) =>
            new(
                async _ =>
                {
                    if (!allowed())
                        return;

                    try
                    {
                        await action();
                    }
                    catch (Exception ex)
                    {
                        showWarning(L.T("İşlem başarısız oldu:\n") + ex.Message);
                    }
                },
                _ => allowed());

        private void Change<T>(
            ref T field, T value, string? dependent = null,
            [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
        {
            if (!Set(ref field, value, property))
                return;

            if (dependent != null)
                OnPropertyChanged(dependent);

            Requery();
        }

        private static void Requery() =>
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }
}
