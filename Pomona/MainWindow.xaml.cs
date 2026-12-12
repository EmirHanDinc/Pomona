using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Pomona.Services;
using Pomona.ViewModels;
using Pomona.Views;

namespace Pomona
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel viewModel;
        private readonly Dictionary<string, EmulatorBar> bars = new(StringComparer.OrdinalIgnoreCase);

        private readonly DispatcherTimer statusTimer = new()
        {
            Interval = TimeSpan.FromSeconds(5)
        };

        private readonly DispatcherTimer rescanTimer = new();
        private bool exiting;

        /// <summary>Parametresiz kullanımda ayarlar ve günlük yalnızca bellekte tutulur.</summary>
        public MainWindow(SettingsStore? store = null, AppLog? log = null)
        {
            InitializeComponent();
            TitleBar.Match(this);

            store ??= new SettingsStore();
            AppSettings settings = store.Current;
            ComponentSet components = ComponentLocator.CreateDefault().Find(settings);

            bool customFolder = Directory.Exists(settings.VmFolder);
            string vmDirectory = customFolder ? settings.VmFolder : AppPaths.VmDirectory;

            ScanLocationStore locations = ScanLocationStore.CreateDefault();

            var reims = new ReimsCtlClient(components.ReimsCtl);
            var guestRunner = new GuestRunner(components.QemuSystem, components.QemuImg);
            log ??= new AppLog();

            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            var updates = new UpdateViewModel(
                () => UpdateChecker.CheckAsync(http, typeof(MainWindow).Assembly.GetName().Version!),
                OpenPage,
                // Kaynaktan çalışan kopyanın üstüne kurulum yapılmaz.
                AppUpdater.IsInstalledCopy(AppContext.BaseDirectory)
                    ? async (update, percent) =>
                    {
                        string setup = await AppUpdater.DownloadAsync(
                            http, update, Path.Combine(Path.GetTempPath(), "Pomona-guncelleme"), percent);

                        percent.Report(100);
                        log.Info(L.T("Güncelleme"), L.F("{0} sürümü kuruluyor.", update.Version));
                        AppUpdater.Run(setup, Environment.ProcessPath!);
                        Application.Current.Shutdown();
                    }
                    : null);
            updates.Failed = ShowWarning;
            updates.Blocked = () => viewModel!.ProtectionReason == null
                ? null
                : L.T("Güncellemeden önce çalışan makineyi kapatın veya süren işlemin bitmesini bekleyin.");

            viewModel = new MainViewModel(
                locations,
                new VmScanner(),
                new GuestAwareBackend(reims, guestRunner),
                () => PickFolder(L.T("Sanal makinelerin bulunduğu klasörü seç")),
                ShowWarning,
                Confirm,
                new CreateOptions(
                    vmDirectory,
                    AppPaths.InstallerDirectories,
                    HostResources.Read,
                    PickInstaller,
                    customFolder),
                new ManageOptions(components.QemuImg, PickFolder, customFolder,
                    () => PerfHost.Read(vmDirectory), reims.GpusAsync,
                    () => OpenPage(new Uri("ms-settings:display-advanced")),
                    new PerformanceStore(AppPaths.PerformanceFile),
                    pid => PerfSample.Read(pid, vmDirectory),
                    new BackupHistory(AppPaths.BackupsFile),
                    (name, folder) => DesktopShortcut.Create(
                        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                        name, folder, Environment.ProcessPath!)),
                new SettingsOptions(
                    store, new RegistryStartup(), PickFolder, PickProgram,
                    components.ReimsCtl, components.QemuSystem,
                    new ComponentUpdateViewModel(
                        new RuntimeInstaller(http, ComponentLocator.CreateDefault().RuntimeRoot),
                        components.Source, components.Source == L.T("Pomona paketi"),
                        () => viewModel!.Machines.Any(m => m.CanStop),
                        Confirm, log)),
                log,
                () => HostProbe.ReadAsync(vmDirectory, reims.DoctorAsync),
                VmWindow.CheckAsync,
                new ReportOptions(
                    PickReportFile,
                    () => HostProbe.ReadAsync(vmDirectory, reims.DoctorAsync),
                    ShowInformation),
                updates,
                new MacVersions(AppPaths.MacVersionsFile),
                new GuestOptions(guestRunner, PickIso, url => OpenPage(new Uri(url)), http));

            viewModel.SystemCheck = new SystemCheckViewModel(new SystemCheckOptions(
                () => ComponentLocator.CreateDefault().Find(store.Current),
                HostChecks.HypervisorPlatformReady,
                HostChecks.VulkanPresent,
                HostChecks.EnableHypervisorPlatformAsync,
                () =>
                {
                    if (viewModel.ProtectionReason != null)
                    {
                        ShowWarning(L.T("Kurulumu açmadan önce çalışan makineyi kapatın veya süren işlemin bitmesini bekleyin."));
                        return;
                    }

                    System.Diagnostics.Process.Start(Environment.ProcessPath!, "--setup").Dispose();
                    Application.Current.Shutdown();
                },
                () => OpenPage(new Uri(Path.Combine(Environment.SystemDirectory, "OptionalFeatures.exe"))),
                () => OpenPage(new Uri("ms-settings:windowsupdate"))));

            // Çalışan makinenin penceresine denetim çubuğu eklenir.
            viewModel.MachineStarted += async (folder, pid) =>
            {
                // Linux ve Windows pencereleri kendi simgesini ve başlığını alır.
                if (GuestStore.Read(folder) is GuestConfig guest)
                {
                    await GuestWindow.StyleAsync(folder, guest, pid);
                    return;
                }

                if (store.Current.EmulatorControls)
                    await AttachBarAsync(folder, pid);
            };

            var protection = new RunProtection(
                new WindowsGuard(() => new WindowInteropHelper(this).Handle));

            void Protect()
            {
                string? reason = store.Current.ProtectRunning ? viewModel.ProtectionReason : null;
                bool was = protection.Reason != null;

                // Gizliyken başlatılan makine için pencere görev çubuğuna döner.
                if (reason != null && IsLoaded && !IsVisible)
                {
                    WindowState = WindowState.Minimized;
                    Show();
                }

                if (protection.Set(reason) && was != (reason != null))
                {
                    log.Info("Pomona", reason != null
                        ? L.T("Koruma açık: Windows kapanışı bekletilir, bilgisayar uyumaz.")
                        : L.T("Koruma kapandı."));
                }
            }

            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.ProtectionReason))
                    Protect();
            };

            // Kapanış, yeniden başlatma ve oturum kapatmada Windows kullanıcıya sorar.
            // Neden görünen pencereye kayıtlı olduğundan kapanışı o pencere de reddeder.
            SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(
                (nint window, int message, nint wParam, nint lParam, ref bool handled) =>
                {
                    const int QueryEndSession = 0x11;

                    if (message == QueryEndSession && protection.Reason != null)
                        handled = true;

                    return 0;
                });

            SessionEndingCancelEventHandler sessionEnding = (_, e) =>
            {
                viewModel.SavePerformance();

                if (protection.Reason != null)
                {
                    log.Warn("Pomona", L.T("Windows kapanmak istedi; ") + protection.Reason);
                    e.Cancel = true;
                }
            };

            if (Application.Current != null)
                Application.Current.SessionEnding += sessionEnding;

            viewModel.Settings.Saved += (_, _) =>
            {
                ScheduleRescan(store.Current.RescanMinutes);
                Protect();
            };

            rescanTimer.Tick += async (_, _) =>
            {
                // Süren bir işlemin ortasında liste yenilenmez.
                if (!viewModel.Manage.IsRunning && !viewModel.Create.IsRunning)
                    await viewModel.ScanAsync();
            };

            viewModel.HypervisorReady = HostChecks.HypervisorPlatformReady;
            viewModel.ShowFailure = (message, details) => Ask(() =>
            {
                PromptWindow.Tell(this, message, PromptKind.Warning, details);
                return true;
            });

            DataContext = viewModel;

            statusTimer.Tick += async (_, _) => await viewModel.RefreshStatesAsync();

            // Makineler arası ağın sanal anahtarı; yalnızca 127.0.0.1'de dinler.
            LanHub? hub = LanHub.TryStart(MachineLan.Port);
            Closed += (_, _) => hub?.Dispose();
            if (hub == null)
                log.Warn(L.T("Makineler arası ağ"), L.F("{0} numaralı port kullanımda.", MachineLan.Port));

            var backupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            backupTimer.Tick += async (_, _) => await viewModel.AutoBackupAsync(
                store.Current.AutoBackupDays, store.Current.AutoBackupFolder, DateTime.Now);
            backupTimer.Start();
            Closed += (_, _) => backupTimer.Stop();

            Loaded += async (_, _) =>
            {
                await viewModel.InitializeAsync(settings.ScanOnStartup || PendingStart != null);

                if (PendingStart is string requested)
                {
                    PendingStart = null;
                    await StartRequestedAsync(requested);
                }
                statusTimer.Start();
                ScheduleRescan(settings.RescanMinutes);

                if (settings.CheckForUpdates)
                    await updates.CheckAsync();
            };

            Closing += (_, e) =>
            {
                // Kopyalama veya disk işlemi yarıda kesilmesin.
                if (viewModel.Manage.IsRunning)
                {
                    ShowWarning(L.T("Bir yönetim işlemi sürüyor. Bitmesini bekleyin veya iptal edin."));
                    e.Cancel = true;
                    return;
                }

                // Bildirim alanında kalma: Çıkış ve güncelleme bu yoldan geçmez.
                if (!exiting && store.Current.CloseToTray)
                {
                    e.Cancel = true;

                    // Gizli pencere Windows kapanışını bekletemez; koruma sürerken küçültülür.
                    if (protection.Reason != null)
                        WindowState = WindowState.Minimized;
                    else
                        Hide();

                    return;
                }

                if (!viewModel.Create.IsRunning)
                    return;

                if (Confirm(L.T("Makine oluşturma sürüyor. Kapatırsanız iptal edilir ve yarım dosyalar kalabilir. Yine de kapatılsın mı?")))
                {
                    viewModel.Create.Cancel();
                }
                else
                {
                    e.Cancel = true;
                    exiting = false;
                }
            };

            var tray = new TrayIcon(
                () => viewModel.Machines, viewModel.StartCommand, viewModel.ShutdownCommand, viewModel.ResumeCommand, ShowAgain,
                () =>
                {
                    exiting = true;
                    ShowAgain();
                    Close();
                });

            viewModel.MachineStopped += name =>
            {
                if (!IsActive)
                    tray.Notify("Pomona", L.F("{0} kapandı.", name));
            };

            Closed += (_, _) =>
            {
                tray.Dispose();

                foreach (EmulatorBar bar in bars.Values.ToArray())
                    bar.Close();

                statusTimer.Stop();
                rescanTimer.Stop();
                viewModel.SavePerformance();
                protection.Set(null);

                if (Application.Current != null)
                    Application.Current.SessionEnding -= sessionEnding;
            };
        }

        /// <summary>Kısayoldan açılışta, ilk tarama bitince başlatılacak makine klasörü.</summary>
        public string? PendingStart { get; set; }

        public async Task StartRequestedAsync(string folder)
        {
            if (viewModel.Machines.Count == 0)
                await viewModel.ScanAsync();

            VirtualMachineViewModel? machine = viewModel.Machines.FirstOrDefault(m =>
                m.FolderPath.TrimEnd('\\').Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

            if (machine == null)
                ShowWarning(L.F("Kısayoldaki makine bulunamadı:\n{0}", folder));
            else if (machine.CanStart)
                viewModel.StartCommand.Execute(machine);
        }

        private async Task AttachBarAsync(string folder, int pid)
        {
            // Makine penceresi süreçten biraz sonra açılır.
            for (int attempt = 0; attempt < 60; attempt++)
            {
                nint window = EmulatorWindow.Find(pid);

                // Ekran dışında tutulan pencere (WSM) için Pomona açık kalır; uyarıyı VmWindow verir.
                if (window != 0 && EmulatorWindow.VisibleBounds(window).Left > -30000)
                {
                    if (bars.Remove(folder, out EmulatorBar? old))
                        old.Close();

                    var bar = new EmulatorBar(viewModel, folder, window, pid, ShowAgain);
                    bar.Closed += (_, _) =>
                    {
                        if (bars.GetValueOrDefault(folder) == bar)
                            bars.Remove(folder);
                    };
                    bar.WindowGone += OnEmulatorClosed;
                    bars[folder] = bar;

                    // Pomona küçülünce klavye başka bir programa değil makine penceresine geçsin.
                    EmulatorWindow.Activate(window);
                    WindowState = WindowState.Minimized;
                    return;
                }

                await Task.Delay(500);
            }
        }

        private void OnEmulatorClosed(string folder)
        {
            // Yeniden başlatmada pencere kısa süreliğine kapanır; Pomona küçük kalır.
            bool busy = viewModel.Machines.Any(m =>
                m.IsBusy && m.FolderPath.Equals(folder, StringComparison.OrdinalIgnoreCase));

            if (!busy && bars.Count == 0)
                ShowAgain();
        }

        public void ShowAgain()
        {
            if (!IsVisible)
                Show();

            if (WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(this);

            Activate();
        }

        // Onay ve uyarılar küçültülmüş pencerenin arkasında kalmasın.
        private bool Ask(Func<bool> show)
        {
            bool minimized = WindowState == WindowState.Minimized;

            if (minimized || !IsVisible)
                ShowAgain();

            bool result = show();

            if (minimized && bars.Count > 0)
                WindowState = WindowState.Minimized;

            return result;
        }

        private void ScheduleRescan(int minutes)
        {
            rescanTimer.Stop();

            if (minutes <= 0)
                return;

            rescanTimer.Interval = TimeSpan.FromMinutes(minutes);
            rescanTimer.Start();
        }

        private string? PickProgram(string fileName)
        {
            var dialog = new OpenFileDialog
            {
                Title = L.F("{0} dosyasını seç", fileName),
                Filter = $"{fileName}|{fileName}"
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private void OpenPage(Uri page)
        {
            try
            {
                Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                ShowWarning(L.T("Tarayıcı açılamadı:\n") + exception.Message + "\n\n" + page);
            }
        }

        private string? PickReportFile(string fileName)
        {
            var dialog = new SaveFileDialog
            {
                Title = L.T("Hata raporunu kaydet"),
                FileName = fileName,
                Filter = L.T("Metin dosyası (*.txt)|*.txt")
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private void ShowInformation(string message) => PromptWindow.Tell(this, message);

        public void ShowCreatePage() => viewModel.CurrentPage = Page.Create;

        private string? PickFolder(string title)
        {
            var dialog = new OpenFolderDialog
            {
                Title = title,
                Multiselect = false
            };

            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }

        private string? PickInstaller()
        {
            var dialog = new OpenFileDialog
            {
                Title = L.T("macOS installer dosyasını seç"),
                Filter = L.T("Installer imajı (*.img;*.dmg;*.iso)|*.img;*.dmg;*.iso")
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private string? PickIso()
        {
            var dialog = new OpenFileDialog
            {
                Title = L.T("Kurulum ISO'sunu seç"),
                Filter = L.T("ISO imajı (*.iso)|*.iso")
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private bool Confirm(string message) =>
            Ask(() => PromptWindow.Ask(this, message));

        private void ShowWarning(string message) =>
            Ask(() =>
            {
                PromptWindow.Tell(this, message, PromptKind.Warning);
                return true;
            });
    }
}
