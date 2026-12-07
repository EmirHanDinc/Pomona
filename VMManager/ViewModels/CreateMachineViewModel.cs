using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VMManager.Models;
using VMManager.Services;

namespace VMManager.ViewModels
{
    public class CreateMachineViewModel : ViewModelBase
    {
        // reims-ctl kuralı: 1-64 harf, rakam, '-', '_' veya '.'; '-' ve '.' ile başlayamaz.
        private static readonly Regex NamePattern =
            new(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,63}\z");

        private const int MinimumDiskGiB = 40;
        private const int MaximumDiskGiB = 4000;
        private const int LogLines = 8;

        private readonly IVmBackend backend;
        private readonly string vmDirectory;
        private readonly IReadOnlyList<string> installerDirectories;
        private readonly Func<string, HostInfo> readHost;
        private readonly Func<string?> pickInstaller;
        private readonly Action<string> showWarning;
        private readonly Func<string, bool> confirm;
        private readonly Func<IEnumerable<string>> existingNames;
        private readonly Func<Task> created;

        private readonly Queue<string> logTail = new();
        private CancellationTokenSource? cancellation;
        private HostInfo host;

        private string name = "";
        private int cpus;
        private int memoryGiB;
        private string diskSizeText = "64";
        private string graphics = "reims-vgpu";
        private string resolution = "1920x1080";
        private bool audio = true;
        private bool network = true;
        private bool useDownload;
        private string installerPath = "";
        private string macOsVersion = "tahoe";
        private bool offline;
        private bool isRunning;
        private string log = "";

        public CreateMachineViewModel(
            IVmBackend backend,
            string vmDirectory,
            IReadOnlyList<string> installerDirectories,
            Func<string, HostInfo> readHost,
            Func<string?> pickInstaller,
            Action<string> showWarning,
            Func<string, bool> confirm,
            Func<IEnumerable<string>> existingNames,
            Func<Task> created)
        {
            this.backend = backend;
            this.vmDirectory = vmDirectory;
            this.installerDirectories = installerDirectories;
            this.readHost = readHost;
            this.pickInstaller = pickInstaller;
            this.showWarning = showWarning;
            this.confirm = confirm;
            this.existingNames = existingNames;
            this.created = created;

            host = readHost(vmDirectory);

            CpuChoices = Enumerable.Range(1, host.LogicalCpus).ToArray();
            cpus = Math.Min(4, host.LogicalCpus);

            int[] memory = { 4, 6, 8, 12, 16, 24, 32, 48, 64 };
            MemoryChoices = memory
                .Where(g => host.TotalMemoryGiB <= 0 || g < host.TotalMemoryGiB)
                .DefaultIfEmpty(4)
                .ToArray();
            memoryGiB = MemoryChoices.Contains(8) ? 8 : MemoryChoices[0];

            installerPath = FindInstallers().FirstOrDefault() ?? "";

            CreateCommand = new RelayCommand(
                _ => _ = CreateAsync(),
                _ => !IsRunning && ValidationMessage == null);

            CancelCommand = new RelayCommand(_ => Cancel(), _ => IsRunning);

            BrowseCommand = new RelayCommand(
                _ =>
                {
                    if (pickInstaller() is string path)
                        InstallerPath = path;
                },
                _ => !IsRunning);
        }

        public RelayCommand CreateCommand { get; }
        public RelayCommand CancelCommand { get; }
        public RelayCommand BrowseCommand { get; }

        public int[] CpuChoices { get; }
        public int[] MemoryChoices { get; }
        public string[] GraphicsChoices { get; } = { "reims-vgpu", "vmware-svga" };
        public string[] ResolutionChoices { get; } =
            { "1280x720", "1600x900", "1920x1080", "2560x1440" };
        public string[] MacOsChoices { get; } =
            { "latest", "tahoe", "sequoia", "sonoma", "ventura" };

        public string Name { get => name; set => Change(ref name, value); }
        public int Cpus { get => cpus; set => Change(ref cpus, value); }
        public int MemoryGiB { get => memoryGiB; set => Change(ref memoryGiB, value); }
        public string DiskSizeText { get => diskSizeText; set => Change(ref diskSizeText, value); }
        public string Graphics { get => graphics; set => Change(ref graphics, value); }
        public string Resolution { get => resolution; set => Change(ref resolution, value); }
        public bool Audio { get => audio; set => Change(ref audio, value); }
        public bool Network { get => network; set => Change(ref network, value); }
        public string InstallerPath { get => installerPath; set => Change(ref installerPath, value); }
        public string MacOsVersion { get => macOsVersion; set => Change(ref macOsVersion, value); }
        public bool Offline { get => offline; set => Change(ref offline, value); }

        public bool UseDownload
        {
            get => useDownload;
            set
            {
                Change(ref useDownload, value);
                OnPropertyChanged(nameof(UseInstallerFile));
            }
        }

        public bool UseInstallerFile
        {
            get => !useDownload;
            set => UseDownload = !value;
        }

        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                if (Set(ref isRunning, value))
                {
                    OnPropertyChanged(nameof(IsEditable));
                    System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsEditable => !IsRunning;

        public string Log
        {
            get => log;
            private set => Set(ref log, value);
        }

        public string TargetFolder =>
            Name.Length == 0 ? vmDirectory : Path.Combine(vmDirectory, Name);

        /// <summary>Oluşturmayı engelleyen ilk sorun; yoksa null.</summary>
        public string? ValidationMessage
        {
            get
            {
                if (Name.Length == 0)
                    return "Makine adını yazın.";

                if (!NamePattern.IsMatch(Name))
                    return "Ad en fazla 64 karakter olmalı; yalnızca İngilizce harf, rakam, " +
                           "'-', '_' ve '.' içerebilir, '-' veya '.' ile başlayamaz.";

                if (Name.Contains("backup", StringComparison.OrdinalIgnoreCase))
                    return "Adında \"backup\" geçen klasörler taramada gizlenir; başka bir ad seçin.";

                if (existingNames().Contains(Name, StringComparer.OrdinalIgnoreCase) ||
                    Directory.Exists(TargetFolder) || File.Exists(TargetFolder))
                {
                    return "Bu adda bir makine veya klasör zaten var.";
                }

                if (!int.TryParse(DiskSizeText, out int disk) ||
                    disk < MinimumDiskGiB || disk > MaximumDiskGiB)
                {
                    return $"Disk boyutu {MinimumDiskGiB} ile {MaximumDiskGiB} GB arasında olmalı.";
                }

                if (!UseDownload)
                {
                    if (!File.Exists(InstallerPath))
                        return "Bir installer dosyası seçin (.img veya .dmg).";

                    string extension = Path.GetExtension(InstallerPath);

                    if (!extension.Equals(".img", StringComparison.OrdinalIgnoreCase) &&
                        !extension.Equals(".dmg", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Installer dosyası .img veya .dmg olmalı.";
                    }
                }

                return null;
            }
        }

        /// <summary>Engellemeyen uyarılar.</summary>
        public string? Advice
        {
            get
            {
                var lines = new List<string>();

                if (host.FreeMemoryGiB > 0 && MemoryGiB > host.FreeMemoryGiB)
                {
                    lines.Add(
                        $"Şu an boş bellek {host.FreeMemoryGiB:0.#} GB. Bu makineyi başlatmadan " +
                        "önce çalışan diğer makineleri kapatmanız gerekebilir.");
                }

                if (host.FreeDiskGiB is double free &&
                    int.TryParse(DiskSizeText, out int disk) && disk > free)
                {
                    lines.Add(
                        $"Diskte {free:0} GB boş yer var. Sanal disk kullandıkça büyür ve " +
                        "yer biterse makine hata verir.");
                }

                if (UseDownload && Offline && Network)
                    lines.Add("Çevrimdışı kurulumda ağı kapatmanız önerilir.");

                return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
            }
        }

        /// <summary>Sayfa açıldığında boş bellek ve disk bilgisini yeniler.</summary>
        public void RefreshHost()
        {
            host = readHost(vmDirectory);

            if (InstallerPath.Length == 0)
                InstallerPath = FindInstallers().FirstOrDefault() ?? "";

            Revalidate();
        }

        public void Cancel() => cancellation?.Cancel();

        public async Task CreateAsync()
        {
            if (IsRunning || ValidationMessage != null)
                return;

            var request = new CreateVmRequest(
                Name, Cpus, MemoryGiB, int.Parse(DiskSizeText),
                Graphics, Resolution, Audio, Network,
                UseDownload ? null : InstallerPath,
                UseDownload ? MacOsVersion : null,
                UseDownload && Offline);

            string source = request.InstallerPath != null
                ? "Installer: " + Path.GetFileName(request.InstallerPath)
                : $"macOS {request.MacOsVersion} Apple'dan indirilecek " +
                  (request.Offline ? "(13–20 GB)" : "(yaklaşık 1 GB)");

            if (!confirm(
                $"\"{request.Name}\" oluşturulsun mu?\n\n" +
                $"{request.Cpus} vCPU · {request.MemoryGiB} GB bellek · {request.DiskGiB} GB disk\n" +
                $"{source}\n" +
                $"Klasör: {TargetFolder}\n\n" +
                "OpenCore ve firmware dosyaları internetten indirilebilir. " +
                "Makine otomatik başlatılmaz."))
            {
                return;
            }

            cancellation = new CancellationTokenSource();
            logTail.Clear();
            Log = "Başlıyor…";
            IsRunning = true;

            // Progress, bildirimleri arayüz iş parçacığına taşır.
            var progress = new Progress<string>(Append);

            try
            {
                CommandResult result = await backend.CreateAsync(
                    request, progress, cancellation.Token);

                if (!result.Success)
                {
                    Append("Oluşturma başarısız oldu.");
                    showWarning($"{request.Name} oluşturulamadı.\n\n{result.Error}");
                    return;
                }

                Name = "";
                await created();

                // reims-ctl'in İngilizce çıktısı yerine kurulum adımları gösterilir.
                Log =
                    $"\"{request.Name}\" oluşturuldu. Sanal Makineler sayfasından başlatabilirsiniz.\n\n" +
                    "macOS kurulumu:\n" +
                    "1. Makineyi başlatın; installer macOS Kurtarma ekranını açar.\n" +
                    "2. Disk İzlencesi'nde en büyük \"QEMU HARDDISK\" diskini APFS olarak silin.\n" +
                    "3. Disk İzlencesi'ni kapatıp macOS'i yeniden yükle seçeneğini seçin.\n" +
                    $"4. Kurulum bitince installer'ı çıkarın: reims-ctl eject {request.Name}";
            }
            catch (OperationCanceledException)
            {
                Append("Oluşturma iptal edildi.");
                showWarning(
                    "Oluşturma iptal edildi. Yarım kalan dosyalar şu klasörde olabilir; " +
                    "otomatik silinmedi:\n" + Path.Combine(vmDirectory, request.Name));
            }
            catch (Exception ex)
            {
                showWarning("Oluşturma sırasında hata oluştu:\n" + ex.Message);
            }
            finally
            {
                cancellation.Dispose();
                cancellation = null;
                IsRunning = false;
                Revalidate();
            }
        }

        private IEnumerable<string> FindInstallers()
        {
            foreach (string directory in installerDirectories)
            {
                string[] files;

                try
                {
                    if (!Directory.Exists(directory))
                        continue;

                    files = Directory.GetFiles(directory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                // Yarım indirmeler (.part) listelenmez.
                foreach (string file in files)
                {
                    if (file.EndsWith(".img", StringComparison.OrdinalIgnoreCase) ||
                        file.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
                    {
                        yield return file;
                    }
                }
            }
        }

        private void Append(string line)
        {
            logTail.Enqueue(line);

            while (logTail.Count > LogLines)
                logTail.Dequeue();

            Log = string.Join(Environment.NewLine, logTail);
        }

        private void Change<T>(
            ref T field, T value,
            [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
        {
            if (Set(ref field, value, property))
                Revalidate();
        }

        private void Revalidate()
        {
            OnPropertyChanged(nameof(TargetFolder));
            OnPropertyChanged(nameof(ValidationMessage));
            OnPropertyChanged(nameof(Advice));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
