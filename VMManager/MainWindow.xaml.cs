using System;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using VMManager.Services;
using VMManager.ViewModels;

namespace VMManager
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel viewModel;

        private readonly DispatcherTimer statusTimer = new()
        {
            Interval = TimeSpan.FromSeconds(5)
        };

        public MainWindow()
        {
            InitializeComponent();

            viewModel = new MainViewModel(
                ScanLocationStore.CreateDefault(),
                new VmScanner(),
                new ReimsCtlClient(AppPaths.ReimsCtl),
                () => PickFolder("Sanal makinelerin bulunduğu klasörü seç"),
                ShowWarning,
                Confirm,
                new CreateOptions(
                    AppPaths.VmDirectory,
                    AppPaths.InstallerDirectories,
                    HostResources.Read,
                    PickInstaller),
                new ManageOptions(AppPaths.QemuImg, PickFolder));

            DataContext = viewModel;

            statusTimer.Tick += async (_, _) => await viewModel.RefreshStatesAsync();

            Loaded += async (_, _) =>
            {
                await viewModel.InitializeAsync();
                statusTimer.Start();
            };

            Closing += (_, e) =>
            {
                // Kopyalama veya disk işlemi yarıda kesilmesin.
                if (viewModel.Manage.IsRunning)
                {
                    ShowWarning("Bir yönetim işlemi sürüyor. Bitmesini bekleyin veya iptal edin.");
                    e.Cancel = true;
                    return;
                }

                if (!viewModel.Create.IsRunning)
                    return;

                if (Confirm("Makine oluşturma sürüyor. Kapatırsanız iptal edilir ve yarım " +
                            "dosyalar kalabilir. Yine de kapatılsın mı?"))
                {
                    viewModel.Create.Cancel();
                }
                else
                {
                    e.Cancel = true;
                }
            };

            Closed += (_, _) => statusTimer.Stop();
        }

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
                Title = "macOS installer dosyasını seç",
                Filter = "Installer imajı (*.img;*.dmg)|*.img;*.dmg"
            };

            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        // Varsayılan düğme "Hayır": yanlışlıkla Enter'a basmak işlem başlatmaz.
        private bool Confirm(string message) =>
            MessageBox.Show(
                this,
                message,
                "VM Manager",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes;

        private void ShowWarning(string message) =>
            MessageBox.Show(
                this,
                message,
                "VM Manager",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
    }
}
