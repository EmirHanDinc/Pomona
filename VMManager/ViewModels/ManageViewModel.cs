using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VMManager.Models;
using VMManager.Services;

namespace VMManager.ViewModels
{
    public sealed record ManageOptions(
        string QemuImg, Func<string, string?> PickFolder, bool CustomVmDirectory = false);

    /// <summary>
    /// Makineyi kilitleyip durumunu yeniden doğrulayan, sonra işi çalıştıran köprü.
    /// İş, reims-ctl'in bildirdiği adı alır.
    /// </summary>
    public delegate Task<bool> ManagedRun(
        VirtualMachineViewModel machine, string text, bool mustBeStopped,
        Func<string, Task<bool>> action);

    public class ManageViewModel : ViewModelBase
    {
        private const string Working = "Çalışıyor…";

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

        private string cloneName = "";
        private string cloneParent = "";
        private string snapshotName = "";
        private string deleteConfirmation = "";
        private IReadOnlyList<SnapshotInfo> snapshots = Array.Empty<SnapshotInfo>();
        private SnapshotInfo? selectedSnapshot;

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
            customDirectory = options.CustomVmDirectory;
            this.vmDirectory = vmDirectory;
            this.pickInstaller = pickInstaller;
            this.showWarning = showWarning;
            this.confirm = confirm;
            this.existingNames = existingNames;
            this.machines = machines;
            this.run = run;
            this.rescan = rescan;

            SaveCommand = Command(SaveAsync, () => CanModify);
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
            UnregisterCommand = Command(UnregisterAsync, () => CanModify);
            DeleteCommand = Command(
                DeleteAsync,
                () => CanModify && DeleteConfirmation == machine!.ReimsName);
            RestoreCommand = Command(RestoreAsync, () => !IsRunning && RestoreProblem == null);

            PickCloneParentCommand = new RelayCommand(_ =>
            {
                if (pickFolder("Klonun oluşturulacağı klasörü seç") is string folder)
                    CloneParent = folder;
            });

            PickRestoreSourceCommand = new RelayCommand(_ =>
            {
                if (pickFolder("Yedek veya makine klasörünü seç") is string folder)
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
        public RelayCommand EjectCommand { get; }
        public RelayCommand InsertCommand { get; }
        public RelayCommand BackupCommand { get; }
        public RelayCommand CloneCommand { get; }
        public RelayCommand ListSnapshotsCommand { get; }
        public RelayCommand CreateSnapshotCommand { get; }
        public RelayCommand ApplySnapshotCommand { get; }
        public RelayCommand DeleteSnapshotCommand { get; }
        public RelayCommand UnregisterCommand { get; }
        public RelayCommand DeleteCommand { get; }
        public RelayCommand RestoreCommand { get; }
        public RelayCommand PickCloneParentCommand { get; }
        public RelayCommand PickRestoreSourceCommand { get; }
        public RelayCommand ToggleRestoreCommand { get; }
        public RelayCommand CancelCommand { get; }

        // DURUM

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

        private string Installer =>
            machine?.Model.Settings.GetValueOrDefault("q35.installer", "") ?? "";

        private bool HasInstaller => Installer.Length > 0;

        public string InstallerText => HasInstaller ? Installer : "Takılı installer yok.";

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
                ? "Klon için ad yazın."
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
                    return "Yedek klasörünü seçin.";

                if (!File.Exists(Path.Combine(RestoreSource, "vm.toml")))
                    return "Seçilen klasörde vm.toml yok.";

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
                Snapshots = Array.Empty<SnapshotInfo>();
                SelectedSnapshot = null;

                if (!IsRunning)
                    Status = "";
            }

            if (!sameFolder || changedOutside)
                LoadSettings();

            OnPropertyChanged(nameof(InstallerText));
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
            OnPropertyChanged(nameof(InstallerText));
        }

        // İŞLEMLER

        private async Task SaveAsync()
        {
            VirtualMachineViewModel target = machine!;
            var wanted = new VmSettings(Cpus, MemoryMiB, Graphics, Resolution, Audio, Network);
            VmSettings current = VmSettings.From(target.Model);

            if (ManageCommands.Set(target.ReimsName!, current, wanted) == null)
            {
                Status = "Değişiklik yok.";
                return;
            }

            string note = wanted.Graphics != current.Graphics
                ? "\n\nGrafik değişince reims-ctl OpenCore imajını yeniden oluşturur."
                : "";

            if (!confirm($"\"{target.Name}\" ayarları değiştirilsin mi?{note}"))
                return;

            await ReimsAsync(target, "Ayarlar kaydediliyor…", true,
                name => ManageCommands.Set(name, current, wanted)!,
                "Ayarlar kaydedildi; sonraki başlatmada geçerli olur.");
        }

        private async Task EjectAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (!confirm(
                $"\"{target.Name}\" makinesinden installer çıkarılsın mı?\n\n" +
                "macOS kurulumu henüz bitmediyse çıkarmayın. Installer dosyası silinmez."))
            {
                return;
            }

            await ReimsAsync(target, "Installer çıkarılıyor…", false,
                ManageCommands.Eject, "Installer çıkarıldı.");
        }

        private async Task InsertAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (pickInstaller() is not string installer ||
                !confirm($"\"{target.Name}\" makinesine sonraki başlatma için takılsın mı?\n\n{installer}"))
            {
                return;
            }

            await ReimsAsync(target, "Installer takılıyor…", false,
                name => ManageCommands.Insert(name, installer), "Installer takıldı.");
        }

        private async Task BackupAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (pickFolder("Yedeğin kaydedileceği klasörü seç") is not string destination ||
                !confirm(
                    $"\"{target.Name}\" yedeklensin mi?\n\nHedef: {destination}\n\n" +
                    "Kopyalama bitene kadar makineyi başka bir araçtan başlatmayın."))
            {
                return;
            }

            await LongAsync(() => run(target, "Yedekleniyor…", true, async _ =>
            {
                string folder = await VmBackup.CopyAsync(
                    target.Model, destination, Report(), cancellation!.Token);

                Status = "Yedek hazır: " + folder;
                return true;
            }), cancellable: true);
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
                showWarning("Makinenin disk dosyası bulunamadı.");
                return;
            }

            if (!confirm(
                $"\"{target.Name}\" diski kopyalanarak \"{name}\" oluşturulsun mu?\n\n" +
                $"Klasör: {directory ?? Path.Combine(vmDirectory, name)}\n\n" +
                "Klon yeni bir Mac kimliği alır; içinde macOS kuruluysa ilk açılışta " +
                "Kurulum Yardımcısı çalışır."))
            {
                return;
            }

            string[] arguments = ManageCommands.CreateFromDisk(
                name, disk, VmSettings.From(target.Model), directory: directory);

            await LongAsync(() => run(target, "Klonlanıyor…", true, async _ =>
            {
                if (!await ExecuteAsync(arguments))
                    return false;

                Status = $"\"{name}\" oluşturuldu.";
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
                showWarning("Yedekte disk dosyası bulunamadı.");
                return;
            }

            string opencore = Path.Combine(
                source, backup.Settings.GetValueOrDefault("q35.opencore", ""));
            bool keepIdentity = File.Exists(opencore);

            if (!confirm(
                $"Bu klasörden \"{name}\" adlı yeni bir makine oluşturulsun mu?\n\n{source}\n\n" +
                "Dosyalar kopyalanır; kaynak ve mevcut makineler değişmez." +
                (keepIdentity
                    ? "\nAynı Mac kimliği korunur: aslı hâlâ duruyorsa ikisini aynı anda çalıştırmayın."
                    : "\nOpenCore imajı bulunamadı; makine yeni bir Mac kimliği alır.")))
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
                if (!await ExecuteAsync(arguments))
                    return false;

                Status = $"\"{name}\" geri yüklendi.";
                RestoreName = "";
                return true;
            }

            // Kaynak kayıtlı bir makineyse kilitlenir ve durmuş olmalıdır.
            VirtualMachineViewModel? known = machines().FirstOrDefault(m =>
                m.ReimsName != null && VmBackup.IsInside(source, m.FolderPath));

            await LongAsync(
                () => known != null ? run(known, "Kopyalanıyor…", true, _ => Create()) : Create(),
                cancellable: true);
        }

        private async Task LoadSnapshotsAsync()
        {
            VirtualMachineViewModel target = machine!;

            await run(target, "Anlık görüntüler okunuyor…", true, async _ =>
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
                showWarning("Anlık görüntü yalnızca qcow2 disklerde desteklenir.");
                return;
            }

            string question = action switch
            {
                SnapshotAction.Create => $"\"{name}\" anlık görüntüsü alınsın mı?",
                SnapshotAction.Apply =>
                    $"Disk \"{name}\" anlık görüntüsüne DÖNDÜRÜLSÜN mü?\n\n" +
                    "O tarihten sonra diske yazılan her şey kaybolur.",
                _ => $"\"{name}\" anlık görüntüsü KALICI OLARAK silinsin mi?"
            };

            if (!confirm(question))
                return;

            string disk = Path.Combine(target.FolderPath, target.Model.Disk);

            await LongAsync(() => run(target, "Anlık görüntü işleniyor…", true, async _ =>
            {
                // Aynı adlı iki görüntü, hangisinin kullanılacağını belirsizleştirir.
                if (action == SnapshotAction.Create &&
                    (await snapshotTool.ListAsync(disk)).Any(s => s.Name == name))
                {
                    showWarning("Bu adda bir anlık görüntü zaten var.");
                    return false;
                }

                await snapshotTool.ChangeAsync(action, disk, name);
                await ReadSnapshotsAsync(target);

                Status = "Anlık görüntü işlemi tamamlandı.";
                SnapshotName = "";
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
            Status = list.Count == 0 ? "Anlık görüntü yok." : $"{list.Count} anlık görüntü.";
        }

        private async Task UnregisterAsync()
        {
            VirtualMachineViewModel target = machine!;

            if (!confirm(
                $"\"{target.Name}\" reims-ctl listesinden kaldırılsın mı?\n\n" +
                $"Disk ve diğer dosyalar silinmez:\n{target.FolderPath}\n\n" +
                "reims-ctl'de yeniden kaydetme komutu yoktur. Tekrar kullanmak için " +
                "\"Yedekten Geri Yükle\" ile bu klasörden bir kopya oluşturmanız gerekir."))
            {
                return;
            }

            await ReimsAsync(target, "Listeden kaldırılıyor…", true,
                ManageCommands.Unregister, "Listeden kaldırıldı; dosyalar yerinde duruyor.");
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
                $"\"{target.Name}\" ve TÜM DOSYALARI KALICI OLARAK silinsin mi?\n\n" +
                $"{target.FolderPath}\n\n" +
                "Sanal disk, içindeki işletim sistemi ve veriler geri getirilemez."))
            {
                return;
            }

            DeleteConfirmation = "";

            await ReimsAsync(target, "Siliniyor…", true,
                ManageCommands.DeleteWithFiles, "Makine ve dosyaları silindi.");
        }

        private string? DeleteBlocker(VirtualMachineViewModel target)
        {
            if (Path.GetFileName(target.FolderPath)
                .Contains("backup", StringComparison.OrdinalIgnoreCase))
            {
                return "Yedek klasörleri uygulamadan silinmez.";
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
                    return $"\"{other.Name}\" bu klasördeki dosyaları kullanıyor; silinmedi.";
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
                Status = "İşlem başarısız oldu.";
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
                    Status = "İşlem yapılmadı.";
            }
            catch (OperationCanceledException)
            {
                Status = "İptal edildi. reims-ctl yarım bir klasör bırakmış olabilir; " +
                         "otomatik silinmedi.";
            }
            catch (Exception ex)
            {
                Status = "İşlem başarısız oldu.";
                showWarning("İşlem başarısız oldu:\n" + ex.Message);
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
                        showWarning("İşlem başarısız oldu:\n" + ex.Message);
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
