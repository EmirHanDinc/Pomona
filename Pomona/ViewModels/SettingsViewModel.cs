using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Ayarlar ekranının dış bağımlılıkları.</summary>
    public sealed record SettingsOptions(
        SettingsStore Store,
        IStartupRegistration? Startup,
        Func<string, string?> PickFolder,
        Func<string, string?> PickProgram,
        string ActiveReimsCtl,
        string ActiveQemu,
        ComponentUpdateViewModel? Components = null);

    public sealed record LanguageChoice(string Code, string Title)
    {
        public override string ToString() => Title;
    }

    public sealed record RescanChoice(int Minutes, string Title)
    {
        public override string ToString() => Title;
    }

    public class SettingsViewModel : ViewModelBase
    {
        private readonly SettingsOptions options;
        private readonly ScanLocationStore locations;
        private readonly Action<string> showWarning;
        private readonly Func<System.Threading.Tasks.Task> rescan;
        private readonly AppLog log;

        private string reimsCtlPath = "";
        private string qemuPath = "";
        private string vmFolder = "";
        private bool lightTheme;
        private bool scanOnStartup;
        private int rescanMinutes;
        private bool startWithWindows;
        private bool checkForUpdates;
        private bool protectRunning;
        private bool emulatorControls;
        private bool closeToTray;
        private int autoBackupDays;
        private string autoBackupFolder = "";
        private string language = "";
        private string? selectedLocation;
        private string status = "";

        public SettingsViewModel(
            SettingsOptions options,
            ScanLocationStore locations,
            Action<string> showWarning,
            Func<System.Threading.Tasks.Task> rescan,
            AppLog log)
        {
            this.options = options;
            this.locations = locations;
            this.showWarning = showWarning;
            this.rescan = rescan;
            this.log = log;

            SaveCommand = new RelayCommand(_ => Save());

            BrowseReimsCommand = new RelayCommand(_ =>
                ReimsCtlPath = options.PickProgram("reims-ctl.exe") ?? ReimsCtlPath);
            BrowseQemuCommand = new RelayCommand(_ =>
                QemuPath = options.PickProgram("qemu-system-x86_64.exe") ?? QemuPath);
            BrowseVmFolderCommand = new RelayCommand(_ =>
                VmFolder = options.PickFolder(L.T("Yeni makinelerin oluşturulacağı klasörü seç")) ?? VmFolder);

            AddLocationCommand = new RelayCommand(_ =>
            {
                if (options.PickFolder(L.T("Sanal makinelerin bulunduğu klasörü seç")) is string folder &&
                    locations.Add(folder))
                {
                    LocationsChanged(L.T("Tarama konumu eklendi: ") + folder);
                }
            });

            RemoveLocationCommand = new RelayCommand(
                _ =>
                {
                    string folder = SelectedLocation!;

                    if (locations.Remove(folder))
                        LocationsChanged(L.T("Tarama konumu kaldırıldı (dosyalar silinmedi): ") + folder);
                },
                _ => SelectedLocation != null);

            RestoreLocationsCommand = new RelayCommand(_ =>
            {
                locations.RestoreDefaults();
                LocationsChanged(L.T("Varsayılan tarama konumları eklendi."));
            });

            Refresh();
        }

        /// <summary>Ayarlar kaydedildiğinde: yeniden tarama aralığı hemen uygulanır.</summary>
        public event EventHandler? Saved;

        public RelayCommand SaveCommand { get; }
        public RelayCommand BrowseReimsCommand { get; }
        public RelayCommand BrowseQemuCommand { get; }
        public RelayCommand BrowseVmFolderCommand { get; }
        public RelayCommand AddLocationCommand { get; }
        public RelayCommand RemoveLocationCommand { get; }
        public RelayCommand RestoreLocationsCommand { get; }

        public ObservableCollection<string> Locations { get; } = new();

        public RescanChoice[] RescanChoices { get; } =
        {
            new(0, L.T("Kapalı")),
            new(1, L.T("Her dakika")),
            new(5, L.T("5 dakikada bir")),
            new(15, L.T("15 dakikada bir"))
        };

        public string ActiveReimsCtl => L.T("Şu an kullanılan: ") + options.ActiveReimsCtl;
        public string ActiveQemu => L.T("Şu an kullanılan: ") + options.ActiveQemu;

        public string ReimsCtlPath { get => reimsCtlPath; set => Set(ref reimsCtlPath, value); }
        public string QemuPath { get => qemuPath; set => Set(ref qemuPath, value); }
        public string VmFolder { get => vmFolder; set => Set(ref vmFolder, value); }
        public bool LightTheme { get => lightTheme; set => Set(ref lightTheme, value); }
        public bool ScanOnStartup { get => scanOnStartup; set => Set(ref scanOnStartup, value); }
        public int RescanMinutes { get => rescanMinutes; set => Set(ref rescanMinutes, value); }
        public bool StartWithWindows { get => startWithWindows; set => Set(ref startWithWindows, value); }
        public bool CheckForUpdates { get => checkForUpdates; set => Set(ref checkForUpdates, value); }
        public bool ProtectRunning { get => protectRunning; set => Set(ref protectRunning, value); }
        public bool EmulatorControls { get => emulatorControls; set => Set(ref emulatorControls, value); }
        public bool CloseToTray { get => closeToTray; set => Set(ref closeToTray, value); }
        public int AutoBackupDays { get => autoBackupDays; set => Set(ref autoBackupDays, value); }
        public string AutoBackupFolder { get => autoBackupFolder; set => Set(ref autoBackupFolder, value); }
        public RelayCommand BrowseBackupFolderCommand => new(_ =>
            AutoBackupFolder = options.PickFolder(L.T("Yedeğin kaydedileceği klasörü seç")) ?? AutoBackupFolder);
        public IReadOnlyList<RescanChoice> BackupChoices { get; } = new[]
        {
            new RescanChoice(0, L.T("Kapalı")), new RescanChoice(1, L.T("Her gün")),
            new RescanChoice(7, L.T("Haftada bir")), new RescanChoice(30, L.T("Ayda bir"))
        };
        public ComponentUpdateViewModel? Components => options.Components;
        public string Language { get => language; set => Set(ref language, value); }

        // Dil adları kendi dillerinde yazılır.
        public LanguageChoice[] LanguageChoices { get; } =
        {
            new("", "Windows"),
            new("tr", "Türkçe"),
            new("en", "English")
        };

        public string? SelectedLocation
        {
            get => selectedLocation;
            set
            {
                Set(ref selectedLocation, value);
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        public string Status { get => status; private set => Set(ref status, value); }

        /// <summary>Sayfa açıldığında kayıtlı değerler yeniden yüklenir.</summary>
        public void Refresh()
        {
            AppSettings saved = options.Store.Current;

            ReimsCtlPath = saved.ReimsCtlPath;
            QemuPath = saved.QemuPath;
            VmFolder = saved.VmFolder;
            LightTheme = saved.LightTheme;
            ScanOnStartup = saved.ScanOnStartup;
            RescanMinutes = saved.RescanMinutes;
            CheckForUpdates = saved.CheckForUpdates;
            ProtectRunning = saved.ProtectRunning;
            EmulatorControls = saved.EmulatorControls;
            CloseToTray = saved.CloseToTray;
            AutoBackupDays = saved.AutoBackupDays;
            AutoBackupFolder = saved.AutoBackupFolder;
            Language = saved.Language;
            Status = "";

            try
            {
                StartWithWindows = options.Startup?.IsEnabled ?? false;
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                log.Warn(L.T("Ayarlar"), L.T("Açılışta başlatma durumu okunamadı: ") + ex.Message);
            }

            ShowLocations();
        }

        /// <summary>Kaydedilemeyecek ilk sorun; yoksa null.</summary>
        public string? Problem()
        {
            if (ReimsCtlPath.Length > 0 && !IsProgram(ReimsCtlPath, "reims-ctl.exe"))
                return L.T("reims-ctl yolu var olan bir reims-ctl.exe dosyası olmalı.");

            if (QemuPath.Length > 0 && !IsProgram(QemuPath, "qemu-system-x86_64.exe"))
                return L.T("QEMU yolu var olan bir qemu-system-x86_64.exe dosyası olmalı.");

            if (VmFolder.Length == 0)
                return null;

            if (!Path.IsPathFullyQualified(VmFolder) || !Directory.Exists(VmFolder))
                return L.T("Makine klasörü var olan, tam bir klasör yolu olmalı.");

            // Tarayıcı adında "backup" geçen klasörleri atlar.
            return VmFolder.Contains("backup", StringComparison.OrdinalIgnoreCase)
                ? L.T("Adında \"backup\" geçen bir klasör makine klasörü olamaz.")
                : null;
        }

        private static bool IsProgram(string path, string name) =>
            Path.IsPathFullyQualified(path) && File.Exists(path) &&
            Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase);

        private void Save()
        {
            ReimsCtlPath = ReimsCtlPath.Trim().Trim('"');
            QemuPath = QemuPath.Trim().Trim('"');
            VmFolder = VmFolder.Trim().Trim('"');

            if (Problem() is string problem)
            {
                Status = problem;
                return;
            }

            AppSettings before = options.Store.Current;

            AppSettings wanted = before with
            {
                ReimsCtlPath = ReimsCtlPath,
                QemuPath = QemuPath,
                VmFolder = VmFolder,
                LightTheme = LightTheme,
                ScanOnStartup = ScanOnStartup,
                RescanMinutes = RescanMinutes,
                CheckForUpdates = CheckForUpdates,
                ProtectRunning = ProtectRunning,
                EmulatorControls = EmulatorControls,
                CloseToTray = CloseToTray,
                AutoBackupDays = AutoBackupDays,
                AutoBackupFolder = AutoBackupFolder.Trim(),
                Language = Language
            };

            try
            {
                options.Store.Save(wanted);

                if (options.Startup != null && options.Startup.IsEnabled != StartWithWindows)
                {
                    options.Startup.Set(StartWithWindows);
                    log.Info(L.T("Ayarlar"), StartWithWindows
                        ? L.T("Windows açılışında başlatma açıldı.")
                        : L.T("Windows açılışında başlatma kapatıldı."));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                showWarning(L.T("Ayarlar kaydedilemedi:\n") + ex.Message);
                return;
            }

            // Özel makine klasörü taranmazsa oluşturulan makineler görünmez.
            if (VmFolder.Length > 0 && locations.Add(VmFolder))
                LocationsChanged(L.T("Makine klasörü tarama konumlarına eklendi: ") + VmFolder);

            bool restart = before.ReimsCtlPath != wanted.ReimsCtlPath || before.QemuPath != wanted.QemuPath ||
                           before.VmFolder != wanted.VmFolder || before.LightTheme != wanted.LightTheme ||
                           before.Language != wanted.Language;

            log.Info(L.T("Ayarlar"), L.T("Ayarlar kaydedildi."));
            Status = restart
                ? L.T("Kaydedildi. Yol, klasör ve tema değişiklikleri program yeniden açılınca uygulanır.")
                : L.T("Kaydedildi.");
            Saved?.Invoke(this, EventArgs.Empty);
        }

        private void LocationsChanged(string message)
        {
            try
            {
                locations.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                showWarning(L.T("Konumlar kaydedilemedi:\n") + ex.Message);
            }

            log.Info(L.T("Ayarlar"), message);
            ShowLocations();
            Status = message;
            _ = rescan();
        }

        private void ShowLocations()
        {
            Locations.Clear();

            foreach (string path in locations.Locations)
                Locations.Add(path);

            SelectedLocation = null;
        }
    }
}
