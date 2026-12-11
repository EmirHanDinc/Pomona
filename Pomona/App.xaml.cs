using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Windows;
using Pomona.Services;
using Pomona.ViewModels;
using Pomona.Views;

namespace Pomona
{
    /// <summary>
    /// Açılış: ilk kullanımda veya bileşenler eksikse kurulum ekranı (önce uyumluluk
    /// denetimi), aksi halde doğrudan ana pencere. "--setup" ekranı her durumda gösterir.
    /// </summary>
    public partial class App : Application
    {
        private SingleInstance? instance;

        protected override void OnStartup(StartupEventArgs e)
        {
            EmulatorWindow.SetProcessAppId();

            base.OnStartup(e);

            // Kurulum ekranı "--setup" ile yeniden açılırken eski kopyanın kapanması beklenir.
            instance = SingleInstance.TryAcquire(
                "Pomona.Instance", TimeSpan.FromSeconds(e.Args.Contains("--setup") ? 15 : 0),
                DesktopShortcut.Requested(e.Args));

            if (instance == null)
            {
                Shutdown();
                return;
            }

            instance.OnShowRequested(() => Dispatcher.BeginInvoke(() =>
            {
                string? request = instance!.TakeRequest();

                if (MainWindow is MainWindow main)
                {
                    main.ShowAgain();

                    if (request != null)
                        _ = main.StartRequestedAsync(request);
                }
                else
                    MainWindow?.Activate();
            }));

            var log = new AppLog(AppPaths.LogFile);

            // Beklenmeyen hatalar günlükte kalır ve gösterilir; açılıştakiler de.
            DispatcherUnhandledException += (_, args) =>
            {
                log.Error(L.T("Uygulama"), args.Exception.ToString());
                string message = L.T("Beklenmeyen bir hata oluştu:\n\n") + args.Exception.Message +
                    L.T("\n\nAyrıntılar günlükte:\n") + AppPaths.LogFile;

                try
                {
                    PromptWindow.Tell(MainWindow, message, PromptKind.Error);
                }
                catch (Exception failure)
                {
                    // Pencere açılamıyorsa (ör. tema yüklenemediyse) sistem kutusu gösterilir.
                    log.Error(L.T("Uygulama"), failure.ToString());
                    MessageBox.Show(message, "Pomona", MessageBoxButton.OK, MessageBoxImage.Error);
                }

                // Açık pencere yoksa devam edilemez.
                args.Handled = MainWindow is { IsLoaded: true };
            };

            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                log.Error(L.T("Uygulama"), args.ExceptionObject.ToString() ?? L.T("Bilinmeyen hata"));
            SettingsStore settings = new SettingsStore(AppPaths.SettingsFile).Load();
            L.Use(settings.Current.Language);


            log.Info(L.T("Uygulama"),
                L.F("Pomona {0} açıldı (Windows {1}).", typeof(App).Assembly.GetName().Version?.ToString(3), Environment.OSVersion.Version));

            if (settings.LoadError != null)
                log.Warn(L.T("Ayarlar"), settings.LoadError);

            if (settings.Current.LightTheme)
                Theme.ApplyLight(Resources);

            try
            {
                new RegistryStartup().MigratePrevious();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                log.Warn(L.T("Ayarlar"), L.T("Açılışta başlatma kaydı yenilenemedi: ") + ex.Message);
            }

            ComponentLocator locator = ComponentLocator.CreateDefault();

            if (!NeedsSetup(e.Args.Contains("--setup"), settings.Current.CompatibilityAccepted,
                    locator.Find(settings.Current).IsComplete))
            {
                MainWindow opened = OpenMainWindow(locator, settings, log);
                opened.PendingStart = DesktopShortcut.Requested(e.Args);
                return;
            }

            var setup = new SetupWindow();

            var viewModel = new SetupViewModel(new SetupOptions(
                () => locator.Find(settings.Current),
                HostChecks.HypervisorPlatformReady,
                HostChecks.VulkanPresent,
                new RuntimeInstaller(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, locator.RuntimeRoot),
                message => PromptWindow.Ask(setup, message, PromptKind.Question),
                async () =>
                {
                    HostSpecs specs = await HostProbe.ReadAsync(
                        Directory.Exists(settings.Current.VmFolder) ? settings.Current.VmFolder : AppPaths.VmDirectory,
                        new ReimsCtlClient(locator.Find(settings.Current).ReimsCtl).DoctorAsync);

                    // Başka bilgisayarlardaki sorunları incelemek için günlüğe yazılır.
                    foreach (HostFinding finding in HostAdvisor.Assess(specs).Findings)
                        log.Info(L.T("Uyumluluk"), $"{finding.Title}: {finding.Verdict} · {finding.Value}");

                    return specs;
                },
                () =>
                {
                    try
                    {
                        settings.Save(settings.Current with { CompatibilityAccepted = true });
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Kaydedilemezse denetim sonraki açılışta yeniden gösterilir.
                        log.Warn(L.T("Ayarlar"), L.T("Uyumluluk onayı kaydedilemedi: ") + ex.Message);
                    }
                },
                HostChecks.EnableHypervisorPlatformAsync));

            // Kurulum sonucu da günlükte kalır.
            viewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(SetupViewModel.IsRunning) && !viewModel.IsRunning)
                    log.Info(L.T("Kurulum"), viewModel.Status);
            };

            viewModel.Completed += (_, _) =>
            {
                // Ana pencere önce açılır; son pencere kapanınca uygulama sonlanır.
                // Kurulumdan sonra sıradaki adım işletim sistemi seçimidir.
                OpenMainWindow(locator, settings, log).ShowCreatePage();
                setup.Close();
            };

            setup.DataContext = viewModel;
            MainWindow = setup;
            setup.Show();
        }

        /// <summary>
        /// Kurulum ekranı ilk açılışta veya bileşen eksikken gösterilir. Sanallaştırmanın kapalı
        /// olması her açılışta kurulumu geri getirmez; makine başlatılırken ayrıca söylenir.
        /// </summary>
        public static bool NeedsSetup(bool asked, bool accepted, bool complete) =>
            asked || !accepted || !complete;

        private MainWindow OpenMainWindow(ComponentLocator locator, SettingsStore settings, AppLog log)
        {
            ComponentSet components = locator.Find(settings.Current);

            // Kendi paketimiz veya ayarlardaki QEMU kullanılıyorsa reims-ctl'e yeri bildirilir.
            if (components.Managed &&
                (settings.Current.QemuPath.Length > 0 ||
                 string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REIMS_CTL_QEMU"))))
            {
                Environment.SetEnvironmentVariable("REIMS_CTL_QEMU", components.QemuSystem);
            }

            var window = new MainWindow(settings, log);
            MainWindow = window;
            window.Show();
            return window;
        }
    }
}
