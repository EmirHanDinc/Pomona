using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Seçilebilen işletim sistemi. Version, reims-ctl'in --macos değeridir.</summary>
    public record OsChoice(string Version, string Title, string Detail);

    public class CreateMachineViewModel : ViewModelBase
    {
        private const int MinimumDiskGiB = 40;
        private const int MaximumDiskGiB = 4000;
        private const int LogLines = 8;

        private readonly IVmBackend backend;
        private readonly string vmDirectory;
        private readonly bool customDirectory;
        private readonly IReadOnlyList<string> installerDirectories;
        private readonly Func<string, HostInfo> readHost;
        private readonly Func<string?> pickInstaller;
        private readonly int hostThreads;
        private readonly double hostMemory;
        private readonly Action<string> showWarning;
        private readonly Func<string, bool> confirm;
        private readonly Func<IEnumerable<string>> existingNames;
        private readonly Func<Task> created;
        private int? percent;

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
        private bool useDownload = true;
        private string installerPath = "";
        private string macOsVersion = "tahoe";
        private bool offline;
        private bool isRunning;
        private string log = "";
        private string pendingName = "";
        private bool succeeded;

        public CreateMachineViewModel(
            IVmBackend backend,
            string vmDirectory,
            IReadOnlyList<string> installerDirectories,
            Func<string, HostInfo> readHost,
            Func<string?> pickInstaller,
            Action<string> showWarning,
            Func<string, bool> confirm,
            Func<IEnumerable<string>> existingNames,
            Func<Task> created,
            bool customDirectory = false)
        {
            this.customDirectory = customDirectory;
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
            cpus = HostAdvisor.SuggestCpus(host.LogicalCpus);
            hostThreads = host.LogicalCpus;
            hostMemory = host.TotalMemoryGiB;

            int[] memory = { 4, 6, 8, 12, 16, 24, 32, 48, 64 };
            MemoryChoices = memory
                .Where(g => host.TotalMemoryGiB <= 0 || g < host.TotalMemoryGiB)
                .DefaultIfEmpty(4)
                .ToArray();
            memoryGiB = NearestMemory(HostAdvisor.SuggestMemory(host.TotalMemoryGiB));

            installerPath = FindInstallers().FirstOrDefault() ?? "";

            CreateCommand = new RelayCommand(
                _ => _ = CreateAsync(),
                _ => !IsRunning && ValidationMessage == null);

            CancelCommand = new RelayCommand(_ => Cancel(), _ => IsRunning);
            DismissCommand = new RelayCommand(_ => Log = "", _ => !IsRunning);

            BrowseCommand = new RelayCommand(
                _ =>
                {
                    if (pickInstaller() is string path)
                        InstallerPath = path;
                },
                _ => !IsRunning);
        }

        /// <summary>Oluşturulan makinenin klasörü ve seçilen macOS sürümü (bilinmiyorsa null).</summary>
        public Action<string, string?>? Created { get; set; }

        /// <summary>İndirme veya dönüştürme yüzdesi; bilinmiyorsa null.</summary>
        public int? Percent
        {
            get => percent;
            private set
            {
                if (Set(ref percent, value))
                {
                    OnPropertyChanged(nameof(IsPercentUnknown));
                    OnPropertyChanged(nameof(PercentValue));
                    OnPropertyChanged(nameof(PercentText));
                }
            }
        }

        public bool IsPercentUnknown => IsRunning && percent == null;
        public int PercentValue => percent ?? 0;

        public RelayCommand CreateCommand { get; }
        public RelayCommand CancelCommand { get; }
        public RelayCommand BrowseCommand { get; }
        public RelayCommand DismissCommand { get; }

        /// <summary>Oluşturma başlayınca çağrılır; ilerleme Sanal Makineler sayfasında izlenir.</summary>
        public Action? Started { get; set; }

        /// <summary>Şu an oluşturulan makinenin klasörü; yarım hâli listede gösterilmez.</summary>
        public string? PendingFolder { get; private set; }

        public bool HasProgress => Log.Length > 0;

        public string ProgressTitle => IsRunning
            ? L.F("\"{0}\" oluşturuluyor", pendingName)
            : succeeded ? L.F("\"{0}\" hazır", pendingName) : L.F("\"{0}\" oluşturulamadı", pendingName);

        /// <summary>Sürerken son satır; bitince sonuç ve kurulum adımları.</summary>
        public string ProgressText => IsRunning && logTail.Count > 0 ? logTail.Last() : Log;

        public string PercentText => IsRunning && percent is int value ? L.F("%{0}", value) : "";

        /// <summary>"light", "balanced" veya "fast": işlemci ve belleği birlikte ayarlar.</summary>
        public RelayCommand ProfileCommand => new(p => ApplyProfile(p as string ?? ""), _ => !IsRunning);

        private void ApplyProfile(string profile)
        {
            if (IsRunning)
                return;

            int threads = CpuChoices.Length;
            int balancedCpus = HostAdvisor.SuggestCpus(hostThreads);
            int balancedMemory = HostAdvisor.SuggestMemory(hostMemory);

            (int wantedCpus, int wantedMemory) = profile switch
            {
                "light" => (Math.Min(4, balancedCpus), 4),
                "fast" => (Math.Max(balancedCpus, Math.Min(12, threads - 2)),
                    Math.Max(balancedMemory, Math.Min(32, (int)(hostMemory / 2)))),
                _ => (balancedCpus, balancedMemory)
            };

            Cpus = Math.Clamp(wantedCpus, 1, threads);
            MemoryGiB = NearestMemory(wantedMemory);
        }

        public int[] CpuChoices { get; }
        public int[] MemoryChoices { get; }
        public string[] GraphicsChoices { get; } = { "reims-vgpu", "vmware-svga" };
        public string[] ResolutionChoices { get; } =
            { "1280x720", "1600x900", "1920x1080", "2560x1440" };
        // reims-ctl yalnızca macOS kurar.
        public OsChoice[] OsChoices { get; } =
        {
            new("latest", L.T("En yeni macOS"), L.T("Apple'daki son sürüm")),
            new("tahoe", "macOS Tahoe", L.T("Sürüm 26")),
            new("sequoia", "macOS Sequoia", L.T("Sürüm 15")),
            new("sonoma", "macOS Sonoma", L.T("Sürüm 14")),
            new("ventura", "macOS Ventura", L.T("Sürüm 13"))
        };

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
                    OnPropertyChanged(nameof(ProgressTitle));
                    OnPropertyChanged(nameof(ProgressText));
                    OnPropertyChanged(nameof(PercentText));
                    System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsEditable => !IsRunning;

        public string Log
        {
            get => log;
            private set
            {
                Set(ref log, value);
                OnPropertyChanged(nameof(HasProgress));
                OnPropertyChanged(nameof(ProgressText));
            }
        }

        public string TargetFolder =>
            Name.Length == 0 ? vmDirectory : Path.Combine(vmDirectory, Name);

        /// <summary>Oluşturmayı engelleyen ilk sorun; yoksa null.</summary>
        public string? ValidationMessage
        {
            get
            {
                if (VmNames.Problem(Name, existingNames(), TargetFolder) is string problem)
                    return problem;

                if (!int.TryParse(DiskSizeText, out int disk) ||
                    disk < MinimumDiskGiB || disk > MaximumDiskGiB)
                {
                    return L.F("Disk boyutu {0} ile {1} GB arasında olmalı.", MinimumDiskGiB, MaximumDiskGiB);
                }

                if (!UseDownload)
                {
                    if (!File.Exists(InstallerPath))
                        return L.T("Bir installer dosyası seçin (.img veya .dmg).");

                    string extension = Path.GetExtension(InstallerPath);

                    if (!extension.Equals(".img", StringComparison.OrdinalIgnoreCase) &&
                        !extension.Equals(".dmg", StringComparison.OrdinalIgnoreCase))
                    {
                        return L.T("Installer dosyası .img veya .dmg olmalı.");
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
                        L.F("Şu an boş bellek {0:0.#} GB. Bu makineyi başlatmadan önce çalışan diğer makineleri kapatmanız gerekebilir.", host.FreeMemoryGiB));
                }

                if (host.FreeDiskGiB is double free &&
                    int.TryParse(DiskSizeText, out int disk) && disk > free)
                {
                    lines.Add(
                        L.F("Diskte {0:0} GB boş yer var. Sanal disk kullandıkça büyür ve yer biterse makine hata verir.", free));
                }

                if (UseDownload && Offline && Network)
                    lines.Add(L.T("Çevrimdışı kurulumda ağı kapatmanız önerilir."));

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

        /// <summary>"Bu Bilgisayar" sayfasındaki önerilen ayarları seçer.</summary>
        public void Apply(MachineSuggestion suggestion)
        {
            if (IsRunning)
                return;

            Cpus = Math.Clamp(suggestion.Cpus, 1, CpuChoices.Length);
            MemoryGiB = NearestMemory(suggestion.MemoryGiB);
            Resolution = suggestion.Resolution;
            Graphics = suggestion.Graphics;
        }

        private int NearestMemory(int wanted) =>
            MemoryChoices.Where(g => g <= wanted).DefaultIfEmpty(MemoryChoices[0]).Max();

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
                UseDownload && Offline,
                customDirectory ? TargetFolder : null);

            string source = request.InstallerPath != null
                ? "Installer: " + Path.GetFileName(request.InstallerPath)
                : L.F("macOS {0} Apple'dan indirilecek ", request.MacOsVersion) +
                  (request.Offline ? "(13–20 GB)" : L.T("(yaklaşık 1 GB)"));

            if (!confirm(
                L.F("\"{0}\" oluşturulsun mu?\n\n{1} vCPU · {2} GB bellek · {3} GB disk\n{4}\nKlasör: {5}\n\nOpenCore ve firmware dosyaları internetten indirilebilir. Makine otomatik başlatılmaz.", request.Name, request.Cpus, request.MemoryGiB, request.DiskGiB, source, TargetFolder)))
            {
                return;
            }

            cancellation = new CancellationTokenSource();
            pendingName = request.Name;
            succeeded = false;
            PendingFolder = TargetFolder;
            logTail.Clear();
            Log = L.T("Başlıyor…");
            Percent = null;
            IsRunning = true;
            OnPropertyChanged(nameof(IsPercentUnknown));
            string folder = TargetFolder;
            Started?.Invoke();

            // Progress, bildirimleri arayüz iş parçacığına taşır.
            var progress = new Progress<string>(Append);

            try
            {
                CommandResult result = await backend.CreateAsync(
                    request, progress, cancellation.Token);

                if (!result.Success)
                {
                    Append(L.T("Oluşturma başarısız oldu."));
                    showWarning(L.F("{0} oluşturulamadı.\n\n{1}", request.Name, result.Error));
                    return;
                }

                Name = "";
                Created?.Invoke(folder, request.MacOsVersion is string chosen && chosen != "latest"
                    ? MacVersions.FromInstaller("macOS-" + chosen)
                    : null);
                // Taramada artık görünsün.
                PendingFolder = null;
                succeeded = true;
                await created();

                // reims-ctl'in İngilizce çıktısı yerine kurulum adımları gösterilir.
                Log =
                    L.F("\"{0}\" oluşturuldu. Sanal Makineler sayfasından başlatabilirsiniz.\n\nmacOS kurulumu:\n1. Makineyi başlatın; installer macOS Kurtarma ekranını açar.\n2. Disk İzlencesi'nde en büyük sanal diski (\"QEMU HARDDISK\" veya \"QEMU NVMe\") APFS olarak silin.\n3. Disk İzlencesi'ni kapatıp macOS'i yeniden yükle seçeneğini seçin.\n4. Kurulum bitince makinenin Yönetim sekmesinden installer'ı çıkarın.", request.Name);
            }
            catch (OperationCanceledException)
            {
                Append(L.T("Oluşturma iptal edildi."));
                showWarning(
                    L.T("Oluşturma iptal edildi. Yarım kalan dosyalar şu klasörde olabilir; otomatik silinmedi:\n") + Path.Combine(vmDirectory, request.Name));
            }
            catch (Exception ex)
            {
                showWarning(L.T("Oluşturma sırasında hata oluştu:\n") + ex.Message);
            }
            finally
            {
                cancellation.Dispose();
                cancellation = null;
                PendingFolder = null;
                IsRunning = false;
                Percent = null;
                OnPropertyChanged(nameof(IsPercentUnknown));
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

        private static readonly Regex PercentPattern = new(@": (\d{1,3})% of ");

        private void Append(string line)
        {
            Match match = PercentPattern.Match(line);
            Percent = match.Success ? Math.Min(int.Parse(match.Groups[1].Value), 100) : null;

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
