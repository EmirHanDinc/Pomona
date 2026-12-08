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

            ComponentLocator locator = ComponentLocator.CreateDefault();

            if (!e.Args.Contains("--setup") &&
                locator.Find().IsComplete && HostChecks.HypervisorPlatformReady())
            {
                OpenMainWindow(locator);
                return;
            }

            var setup = new SetupWindow();

            var viewModel = new SetupViewModel(new SetupOptions(
                locator.Find,
                HostChecks.HypervisorPlatformReady,
                HostChecks.VulkanPresent,
                new RuntimeInstaller(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, locator.RuntimeRoot),
                message => MessageBox.Show(setup, message, "VM Manager", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes));

            viewModel.Completed += (_, _) =>
            {
                // Ana pencere önce açılır; son pencere kapanınca uygulama sonlanır.
                // Kurulumdan sonra sıradaki adım işletim sistemi seçimidir.
                OpenMainWindow(locator).ShowCreatePage();
                setup.Close();
            };

            setup.DataContext = viewModel;
            MainWindow = setup;
            setup.Show();
        }

        private MainWindow OpenMainWindow(ComponentLocator locator)
        {
            ComponentSet components = locator.Find();

            // Programın kendi paketi kullanılıyorsa reims-ctl'e QEMU'nun yeri bildirilir.
            if (components.Managed &&
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REIMS_CTL_QEMU")))
            {
                Environment.SetEnvironmentVariable("REIMS_CTL_QEMU", components.QemuSystem);
            }

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            return window;
        }
    }
}
