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
            log ??= new AppLog();

            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            var updates = new UpdateViewModel(
                () => UpdateChecker.CheckAsync(http, typeof(MainWindow).Assembly.GetName().Version!),
                OpenPage);

            viewModel = new MainViewModel(
                locations,
                new VmScanner(),
                reims,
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
                    new BackupHistory(AppPaths.BackupsFile)),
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
                new MacVersions(AppPaths.MacVersionsFile));

            // Çalışan makinenin penceresine denetim çubuğu eklenir.
            viewModel.MachineStarted += async (folder, pid) =>
            {
                if (store.Current.EmulatorControls)
                    await AttachBarAsync(folder, pid);
            };

            var protection = new RunProtection(
                new WindowsGuard(() => new WindowInteropHelper(this).Handle));

            void Protect()
            {
                string? reason = store.Current.ProtectRunning ? viewModel.ProtectionReason : null;
                bool was = protection.Reason != null;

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

            DataContext = viewModel;

            statusTimer.Tick += async (_, _) => await viewModel.RefreshStatesAsync();

            Loaded += async (_, _) =>
            {
                await viewModel.InitializeAsync(settings.ScanOnStartup);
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

                if (!viewModel.Create.IsRunning)
                    return;

                if (Confirm(L.T("Makine oluşturma sürüyor. Kapatırsanız iptal edilir ve yarım dosyalar kalabilir. Yine de kapatılsın mı?")))
                {
                    viewModel.Create.Cancel();
                }
                else
                {
                    e.Cancel = true;
                }
            };

            Closed += (_, _) =>
            {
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

        private void ShowAgain()
        {
            if (WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(this);

            Activate();
        }

        // Onay ve uyarılar küçültülmüş pencerenin arkasında kalmasın.
        private MessageBoxResult Ask(Func<MessageBoxResult> show)
        {
            bool minimized = WindowState == WindowState.Minimized;

            if (minimized)
                ShowAgain();

            MessageBoxResult result = show();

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

        private void ShowInformation(string message) =>
            MessageBox.Show(this, message, "Pomona", MessageBoxButton.OK, MessageBoxImage.Information);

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
                Filter = L.T("Installer imajı (*.img;*.dmg)|*.img;*.dmg")
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        // Varsayılan düğme "Hayır": yanlışlıkla Enter'a basmak işlem başlatmaz.
        private bool Confirm(string message) =>
            Ask(() => MessageBox.Show(
                this,
                message,
                "Pomona",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No)) == MessageBoxResult.Yes;

        private void ShowWarning(string message) =>
            Ask(() => MessageBox.Show(
                this,
                message,
                "Pomona",
                MessageBoxButton.OK,
                MessageBoxImage.Warning));
    }
}
