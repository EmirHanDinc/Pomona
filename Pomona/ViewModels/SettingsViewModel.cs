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
                VmFolder = options.PickFolder("Yeni makinelerin oluşturulacağı klasörü seç") ?? VmFolder);

            AddLocationCommand = new RelayCommand(_ =>
            {
                if (options.PickFolder("Sanal makinelerin bulunduğu klasörü seç") is string folder &&
                    locations.Add(folder))
                {
                    LocationsChanged("Tarama konumu eklendi: " + folder);
                }
            });

            RemoveLocationCommand = new RelayCommand(
                _ =>
                {
                    string folder = SelectedLocation!;

                    if (locations.Remove(folder))
                        LocationsChanged("Tarama konumu kaldırıldı (dosyalar silinmedi): " + folder);
                },
                _ => SelectedLocation != null);

            RestoreLocationsCommand = new RelayCommand(_ =>
            {
                locations.RestoreDefaults();
                LocationsChanged("Varsayılan tarama konumları eklendi.");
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
            new(0, "Kapalı"),
            new(1, "Her dakika"),
            new(5, "5 dakikada bir"),
            new(15, "15 dakikada bir")
        };

        public string ActiveReimsCtl => "Şu an kullanılan: " + options.ActiveReimsCtl;
        public string ActiveQemu => "Şu an kullanılan: " + options.ActiveQemu;

        public string ReimsCtlPath { get => reimsCtlPath; set => Set(ref reimsCtlPath, value); }
        public string QemuPath { get => qemuPath; set => Set(ref qemuPath, value); }
        public string VmFolder { get => vmFolder; set => Set(ref vmFolder, value); }
        public bool LightTheme { get => lightTheme; set => Set(ref lightTheme, value); }
        public bool ScanOnStartup { get => scanOnStartup; set => Set(ref scanOnStartup, value); }
        public int RescanMinutes { get => rescanMinutes; set => Set(ref rescanMinutes, value); }
        public bool StartWithWindows { get => startWithWindows; set => Set(ref startWithWindows, value); }
        public bool CheckForUpdates { get => checkForUpdates; set => Set(ref checkForUpdates, value); }
        public ComponentUpdateViewModel? Components => options.Components;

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
            Status = "";

            try
            {
                StartWithWindows = options.Startup?.IsEnabled ?? false;
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                log.Warn("Ayarlar", "Açılışta başlatma durumu okunamadı: " + ex.Message);
            }

            ShowLocations();
        }

        /// <summary>Kaydedilemeyecek ilk sorun; yoksa null.</summary>
        public string? Problem()
        {
            if (ReimsCtlPath.Length > 0 && !IsProgram(ReimsCtlPath, "reims-ctl.exe"))
                return "reims-ctl yolu var olan bir reims-ctl.exe dosyası olmalı.";

            if (QemuPath.Length > 0 && !IsProgram(QemuPath, "qemu-system-x86_64.exe"))
                return "QEMU yolu var olan bir qemu-system-x86_64.exe dosyası olmalı.";

            if (VmFolder.Length == 0)
                return null;

            if (!Path.IsPathFullyQualified(VmFolder) || !Directory.Exists(VmFolder))
                return "Makine klasörü var olan, tam bir klasör yolu olmalı.";

            // Tarayıcı adında "backup" geçen klasörleri atlar.
            return VmFolder.Contains("backup", StringComparison.OrdinalIgnoreCase)
                ? "Adında \"backup\" geçen bir klasör makine klasörü olamaz."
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
                CheckForUpdates = CheckForUpdates
            };

            try
            {
                options.Store.Save(wanted);

                if (options.Startup != null && options.Startup.IsEnabled != StartWithWindows)
                {
                    options.Startup.Set(StartWithWindows);
                    log.Info("Ayarlar", StartWithWindows
                        ? "Windows açılışında başlatma açıldı."
                        : "Windows açılışında başlatma kapatıldı.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                showWarning("Ayarlar kaydedilemedi:\n" + ex.Message);
                return;
            }

            // Özel makine klasörü taranmazsa oluşturulan makineler görünmez.
            if (VmFolder.Length > 0 && locations.Add(VmFolder))
                LocationsChanged("Makine klasörü tarama konumlarına eklendi: " + VmFolder);

            bool restart = before.ReimsCtlPath != wanted.ReimsCtlPath || before.QemuPath != wanted.QemuPath ||
                           before.VmFolder != wanted.VmFolder || before.LightTheme != wanted.LightTheme;

            log.Info("Ayarlar", "Ayarlar kaydedildi.");
            Status = restart
                ? "Kaydedildi. Yol, klasör ve tema değişiklikleri program yeniden açılınca uygulanır."
                : "Kaydedildi.";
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
                showWarning("Konumlar kaydedilemedi:\n" + ex.Message);
            }

            log.Info("Ayarlar", message);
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
