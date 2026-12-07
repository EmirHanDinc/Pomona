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
                PickFolder,
                ShowWarning);

            DataContext = viewModel;

            statusTimer.Tick += async (_, _) => await viewModel.RefreshStatesAsync();

            Loaded += async (_, _) =>
            {
                await viewModel.InitializeAsync();
                statusTimer.Start();
            };

            Closed += (_, _) => statusTimer.Stop();
        }

        private string? PickFolder()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Sanal makinelerin bulunduğu klasörü seç",
                Multiselect = false
            };

            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }

        private void ShowWarning(string message) =>
            MessageBox.Show(
                this,
                message,
                "VM Manager",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
    }
}
