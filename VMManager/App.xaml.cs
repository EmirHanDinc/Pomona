using System;
using System.Linq;
using System.Net.Http;
using System.Windows;
using VMManager.Services;
using VMManager.ViewModels;
using VMManager.Views;

namespace VMManager
{
    /// <summary>
    /// Açılış: bileşenler eksikse önce kurulum ekranı, tamamsa doğrudan ana pencere.
    /// "--setup" kurulum ekranını her durumda gösterir.
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var log = new AppLog(AppPaths.LogFile);
            SettingsStore settings = new SettingsStore(AppPaths.SettingsFile).Load();

            log.Info("Uygulama", "VM Manager açıldı.");

            if (settings.LoadError != null)
                log.Warn("Ayarlar", settings.LoadError);

            if (settings.Current.LightTheme)
                Theme.ApplyLight(Resources);

            // Beklenmeyen hatalar da günlükte kalsın.
            DispatcherUnhandledException += (_, args) => log.Error("Uygulama", args.Exception.ToString());

            ComponentLocator locator = ComponentLocator.CreateDefault();

            if (!e.Args.Contains("--setup") &&
                locator.Find(settings.Current).IsComplete && HostChecks.HypervisorPlatformReady())
            {
                OpenMainWindow(locator, settings, log);
                return;
            }

            var setup = new SetupWindow();

            var viewModel = new SetupViewModel(new SetupOptions(
                () => locator.Find(settings.Current),
                HostChecks.HypervisorPlatformReady,
                HostChecks.VulkanPresent,
                new RuntimeInstaller(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, locator.RuntimeRoot),
                message => MessageBox.Show(setup, message, "VM Manager", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes));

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
