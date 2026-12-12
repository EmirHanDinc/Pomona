using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Yeni Linux veya Windows makinesi. reims-ctl kullanılmaz; makine Pomona'nın kendi klasörüne yapılır.</summary>
    public sealed class GuestCreateViewModel : ViewModelBase
    {
        private readonly GuestRunner runner;
        private readonly Func<string?> pickIso;
        private readonly Action<string> openLink;
        private readonly Action<string> showWarning;
        private readonly Func<IEnumerable<string>> existingNames;
        private readonly Func<Task> created;
        private readonly double hostMemory;
        private readonly HttpClient? http;
        private readonly Func<string, bool> confirm;
        private readonly string isoFolder;
        private CancellationTokenSource? downloadCancel;

        private GuestOs os = GuestOs.Linux;
        private string name = "";
        private int cpus;
        private int memoryGiB;
        private string diskSizeText = "32";
        private string isoPath = "";
        private bool network = true;
        private bool audio = true;
        private bool isRunning;
        private string status = "";
        private IsoSource? selectedSource;
        private bool isDownloading;
        private int downloadPercent;
        private string downloadStatus = "";

        public GuestCreateViewModel(
            GuestRunner runner, HostInfo host, Func<string?> pickIso, Action<string> openLink,
            Action<string> showWarning, Func<IEnumerable<string>> existingNames, Func<Task> created,
            HttpClient? http = null, Func<string, bool>? confirm = null, string? isoFolder = null)
        {
            this.http = http;
            this.confirm = confirm ?? (_ => true);
            this.isoFolder = isoFolder ?? IsoDownloader.DefaultFolder;
            this.runner = runner;
            this.pickIso = pickIso;
            this.openLink = openLink;
            this.showWarning = showWarning;
            this.existingNames = existingNames;
            this.created = created;

            hostMemory = host.TotalMemoryGiB;
            CpuChoices = Enumerable.Range(1, Math.Max(1, host.LogicalCpus)).ToArray();
            MemoryChoices = new[] { 2, 4, 6, 8, 12, 16, 24, 32 }
                .Where(g => hostMemory <= 0 || g < hostMemory)
                .DefaultIfEmpty(2)
                .ToArray();

            ApplyDefaults();
            selectedSource = Sources.FirstOrDefault();

            CreateCommand = new RelayCommand(_ => _ = CreateAsync(), _ => !IsRunning && !IsDownloading && ValidationMessage == null);
            FindIsoCommand = new RelayCommand(_ => _ = FindIsoAsync(), _ => !IsDownloading && !IsRunning && SelectedSource != null && (http != null || SelectedSource.IsManual));
            CancelDownloadCommand = new RelayCommand(_ => downloadCancel?.Cancel(), _ => IsDownloading);
            BrowseCommand = new RelayCommand(_ =>
            {
                if (pickIso() is string path)
                    IsoPath = path;
            }, _ => !IsRunning);
            DownloadPageCommand = new RelayCommand(_ => openLink(DownloadPage));
        }

        public IReadOnlyList<int> CpuChoices { get; }
        public IReadOnlyList<int> MemoryChoices { get; }

        public RelayCommand CreateCommand { get; }
        public RelayCommand BrowseCommand { get; }
        public RelayCommand DownloadPageCommand { get; }
        public RelayCommand FindIsoCommand { get; }
        public RelayCommand CancelDownloadCommand { get; }

        /// <summary>Seçili işletim sistemi için otomatik indirilebilen ISO'lar.</summary>
        public IReadOnlyList<IsoSource> Sources => IsoCatalog.For(os).ToArray();
        public bool CanDownload => http != null;

        public IsoSource? SelectedSource
        {
            get => selectedSource;
            set
            {
                if (Set(ref selectedSource, value))
                {
                    OnPropertyChanged(nameof(FindText));
                    OnPropertyChanged(nameof(SourceHint));
                }
            }
        }

        /// <summary>Pro gibi sabit adresi olmayan kaynaklarda düğme sayfayı açar.</summary>
        public string FindText => SelectedSource?.IsManual == true ? L.T("Sayfayı Aç") : L.T("Bul ve İndir");

        public string SourceHint => SelectedSource?.IsManual == true
            ? L.T("Pro sürümü için ISO'yu Microsoft'un sayfasından indirin, sonra Gözat ile seçin. Kurulumda Windows Pro'yu seçin; etkinleştirmek için lisans gerekir. Lisans istemiyorsanız Enterprise (90 gün deneme) otomatik indirilir.")
            : "";

        public bool IsDownloading
        {
            get => isDownloading;
            private set
            {
                if (Set(ref isDownloading, value))
                {
                    OnPropertyChanged(nameof(IsEditable));
                    System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public int DownloadPercent { get => downloadPercent; private set => Set(ref downloadPercent, value); }
        public string DownloadStatus { get => downloadStatus; private set => Set(ref downloadStatus, value); }

        public bool IsLinux
        {
            get => os == GuestOs.Linux;
            set
            {
                if (value)
                    SetOs(GuestOs.Linux);
            }
        }

        public bool IsWindows
        {
            get => os == GuestOs.Windows;
            set
            {
                if (value)
                    SetOs(GuestOs.Windows);
            }
        }

        public string Name { get => name; set => Change(ref name, value); }
        public int Cpus { get => cpus; set => Change(ref cpus, value); }
        public int MemoryGiB { get => memoryGiB; set => Change(ref memoryGiB, value); }
        public string DiskSizeText { get => diskSizeText; set => Change(ref diskSizeText, value); }
        public string IsoPath { get => isoPath; set => Change(ref isoPath, value); }
        public bool Network { get => network; set => Set(ref network, value); }
        public bool Audio { get => audio; set => Set(ref audio, value); }

        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                if (Set(ref isRunning, value))
                    OnPropertyChanged(nameof(IsEditable));
            }
        }

        public bool IsEditable => !IsRunning;
        public string Status { get => status; private set => Set(ref status, value); }

        public string TargetFolder => GuestStore.FolderOf(Name.Length > 0 ? Name : "…");

        public string DownloadPage => os == GuestOs.Windows
            ? "https://www.microsoft.com/software-download/windows11"
            : "https://ubuntu.com/download/desktop";

        public string DownloadText => os == GuestOs.Windows
            ? L.T("Windows ISO'sunu Microsoft'tan indir")
            : L.T("Linux ISO'su indir (Ubuntu)");

        /// <summary>Seçilen sisteme göre kurulum ipuçları.</summary>
        public string Guide => os == GuestOs.Windows
            ? L.T("Windows 10 doğrudan kurulur. Windows 11 TPM 2.0 ister ve Pomona'da sanal TPM yoktur: kurulum \"Bu bilgisayar Windows 11'i çalıştıramıyor\" derse Shift+F10 ile komut satırını açıp regedit yazın, HKEY_LOCAL_MACHINE\\SYSTEM\\Setup altına LabConfig anahtarı ve içine BypassTPMCheck, BypassSecureBootCheck ve BypassRAMCheck adlı DWORD (değer 1) ekleyip kuruluma dönün. Disk ve ağ için ek sürücü gerekmez. Kurulum bitince ISO'yu Yönetim bölümünden çıkarın.")
            : L.T("ISO'yu seçip makineyi başlatın; kurulum ekranı açılır. Disk ve ağ için ek sürücü gerekmez. Kurulum bitince ISO'yu Yönetim bölümünden çıkarın. Bazı dağıtımlarda ilk açılışta görüntü için Pencere > Yakınlaştır seçeneği gerekebilir.");

        public string? ValidationMessage
        {
            get
            {
                if (VmNames.Problem(Name, existingNames(), TargetFolder, guest: true) is string problem)
                    return problem;

                int minimum = os == GuestOs.Windows ? 40 : 8;

                if (!int.TryParse(DiskSizeText, out int disk) || disk < minimum || disk > 4000)
                    return L.F("Disk boyutu {0} ile {1} GB arasında olmalı.", minimum, 4000);

                if (!File.Exists(IsoPath) ||
                    !Path.GetExtension(IsoPath).Equals(".iso", StringComparison.OrdinalIgnoreCase))
                {
                    return L.T("Bir kurulum ISO'su seçin (.iso).");
                }

                return null;
            }
        }

        public string? Advice => hostMemory > 0 && MemoryGiB > hostMemory / 2
            ? L.T("Bellek bilgisayarınızın yarısından fazla; Windows'un ve makinenin yavaşlamaması için azaltmayı düşünün.")
            : null;

        private void Change<T>(
            ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
        {
            if (!Set(ref field, value, property))
                return;

            OnPropertyChanged(nameof(TargetFolder));
            OnPropertyChanged(nameof(ValidationMessage));
            OnPropertyChanged(nameof(Advice));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private void SetOs(GuestOs value)
        {
            if (os == value)
                return;

            os = value;
            ApplyDefaults();
            OnPropertyChanged(nameof(IsLinux));
            OnPropertyChanged(nameof(IsWindows));
            OnPropertyChanged(nameof(DownloadPage));
            OnPropertyChanged(nameof(Sources));
            SelectedSource = Sources.FirstOrDefault();
            OnPropertyChanged(nameof(DownloadText));
            OnPropertyChanged(nameof(Guide));
            OnPropertyChanged(nameof(ValidationMessage));
        }

        private void ApplyDefaults()
        {
            bool windows = os == GuestOs.Windows;
            int logical = CpuChoices.Max();

            Cpus = Math.Min(windows ? 4 : 2, logical);
            MemoryGiB = MemoryChoices.OrderBy(g => Math.Abs(g - (windows ? 8 : 4))).First();
            DiskSizeText = windows ? "64" : "32";
        }

        /// <summary>En güncel ISO'yu kaynağından bulur, boyutu gösterip onay alır, indirir ve doğrular.</summary>
        public async Task FindIsoAsync()
        {
            if (SelectedSource is { IsManual: true } manual)
            {
                openLink(manual.Page!);
                DownloadStatus = L.T("Sayfadan ISO'yu indirip Gözat ile seçin.");
                return;
            }

            if (http == null || SelectedSource == null || IsDownloading)
                return;

            using var cancel = new CancellationTokenSource();
            downloadCancel = cancel;
            IsDownloading = true;
            DownloadPercent = 0;
            DownloadStatus = L.T("Güncel sürüm aranıyor…");

            try
            {
                IsoOffer offer = await SelectedSource.Resolve(http, cancel.Token);

                string question = L.F(
                    "{0}\nDosya: {1}\nBoyut: {2}\nKaydedileceği klasör: {3}\n\nİndirilsin mi?",
                    offer.Title, offer.FileName, Size(offer.Size), isoFolder);

                if (offer.Note != null)
                    question = question.Replace("\n\n", "\n\n" + offer.Note + "\n\n");

                if (!confirm(question))
                {
                    DownloadStatus = "";
                    return;
                }

                var progress = new Progress<int>(p =>
                {
                    DownloadPercent = p;
                    DownloadStatus = L.F("İndiriliyor… %{0}", p);
                });

                string path = await IsoDownloader.DownloadAsync(http, offer, isoFolder, progress, cancel.Token);
                IsoPath = path;
                DownloadStatus = L.F("ISO hazır: {0}", offer.FileName);
            }
            catch (OperationCanceledException)
            {
                DownloadStatus = L.T("İndirme iptal edildi.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException)
            {
                DownloadStatus = L.T("ISO indirilemedi.");
                showWarning(L.F("ISO indirilemedi.\n\n{0}", ex.Message));
            }
            finally
            {
                downloadCancel = null;
                IsDownloading = false;
            }
        }

        private static string Size(long bytes) => bytes <= 0
            ? "?"
            : bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

        public async Task CreateAsync()
        {
            if (ValidationMessage != null || IsRunning)
                return;

            var config = new GuestConfig
            {
                Name = Name,
                Os = os,
                Cpus = Cpus,
                MemoryMiB = MemoryGiB * 1024,
                DiskGiB = int.Parse(DiskSizeText),
                Network = Network,
                Audio = Audio,
                Iso = IsoPath
            };

            IsRunning = true;
            Status = L.T("Makine hazırlanıyor…");

            try
            {
                CommandResult result = await runner.CreateFilesAsync(config, CancellationToken.None);

                if (!result.Success)
                {
                    Status = L.T("Makine oluşturulamadı.");
                    showWarning(L.F("{0} oluşturulamadı.\n\n{1}", config.Name, result.Error));
                    return;
                }

                Status = L.F("{0} oluşturuldu.", config.Name);
                Name = "";
                IsoPath = "";
                await created();
                Created?.Invoke();
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>Makine oluşturulunca; Sanal Makineler sayfasına geçilir.</summary>
        public Action? Created { get; set; }
    }
}
