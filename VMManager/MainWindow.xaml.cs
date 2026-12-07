
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace VMManager
{
    public partial class MainWindow : Window
    {
        private readonly List<string> scanLocations = new();

        private readonly HashSet<string> foundVmPaths =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly string userProfile =
            Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile);

        private readonly string settingsDirectory =
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "VMManager");

        private string SettingsFile =>
            Path.Combine(settingsDirectory, "scan-locations.txt");

        private string currentPage = "overview";

        public MainWindow()
        {
            InitializeComponent();

            AddScanLocation(Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "WSM",
                "runtime",
                "reims-ctl",
                "vms"));

            AddScanLocation(Path.Combine(
                userProfile,
                ".local",
                "share",
                "reims-ctl",
                "vms"));

            LoadSavedLocations();

            ShowPage("overview");

            ScanButton_Click(this, new RoutedEventArgs());
        }

        // TARAMA KONUMU EKLEME

        private void AddScanLocation(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            if (!scanLocations.Contains(
                path,
                StringComparer.OrdinalIgnoreCase))
            {
                scanLocations.Add(path);
            }
        }

        private void LoadSavedLocations()
        {
            try
            {
                if (!File.Exists(SettingsFile))
                    return;

                foreach (string path in File.ReadAllLines(SettingsFile))
                {
                    AddScanLocation(path.Trim());
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Kayıtlı konumlar yüklenemedi:\n" + ex.Message,
                    "VM Manager",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void SaveLocations()
        {
            try
            {
                Directory.CreateDirectory(settingsDirectory);

                File.WriteAllLines(SettingsFile, scanLocations);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Konumlar kaydedilemedi:\n" + ex.Message,
                    "VM Manager",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void AddLocation_Click(
            object sender,
            RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Sanal makinelerin bulunduğu klasörü seç",
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
            {
                AddScanLocation(dialog.FolderName);

                SaveLocations();

                ScanStatus.Text =
                    $"Konum eklendi. Toplam kayıtlı konum: {scanLocations.Count}";

                ScanButton_Click(sender, e);
            }
        }

        // SANAL MAKİNE TARAMA

        private bool IsBackupFolder(string path)
        {
            return Path.GetFileName(path).Contains(
                "backup",
                StringComparison.OrdinalIgnoreCase);
        }

        private bool IsVirtualMachineFolder(string folder)
        {
            try
            {
                if (IsBackupFolder(folder))
                    return false;

                if (File.Exists(
                    Path.Combine(folder, "vm.toml")))
                {
                    return true;
                }

                string[] diskExtensions =
                {
                    ".qcow2",
                    ".qcow",
                    ".img",
                    ".raw",
                    ".vmdk",
                    ".vhdx"
                };

                return Directory.GetFiles(
                    folder,
                    "*",
                    SearchOption.TopDirectoryOnly)
                    .Any(file =>
                        diskExtensions.Contains(
                            Path.GetExtension(file),
                            StringComparer.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        private void ScanButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            VmList.Items.Clear();
            VmListAll.Items.Clear();

            foundVmPaths.Clear();

            int foundCount = 0;
            int totalMemoryMiB = 0;

            foreach (string location in scanLocations)
            {
                if (!Directory.Exists(location))
                    continue;

                try
                {
                    var directories = new List<string>();

                    if (IsVirtualMachineFolder(location))
                    {
                        directories.Add(location);
                    }
                    else
                    {
                        directories.AddRange(
                            Directory.GetDirectories(location));
                    }

                    foreach (string folder in directories)
                    {
                        if (IsBackupFolder(folder))
                            continue;

                        if (!IsVirtualMachineFolder(folder))
                            continue;

                        string fullPath = Path.GetFullPath(folder);

                        if (!foundVmPaths.Add(fullPath))
                            continue;

                        VirtualMachine vm =
                            VirtualMachine.FromFolder(fullPath);

                        VmList.Items.Add(vm);
                        VmListAll.Items.Add(vm);

                        totalMemoryMiB += vm.MemoryMiB;

                        foundCount++;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }
            }

            ScanStatus.Text =
                $"{foundCount} sanal makine bulundu";

            MachinePageStatus.Text =
                $"{foundCount} sanal makine bulundu";

            OverviewTotal.Text =
                foundCount.ToString();

            OverviewMemory.Text =
                $"{totalMemoryMiB / 1024.0:0.#} GB";
        }

        // SAYFA YÖNETİMİ

        private void ShowPage(string page)
        {
            // Önce tüm sayfaları gizle.
            OverviewPage.Visibility = Visibility.Collapsed;
            MachinesPage.Visibility = Visibility.Collapsed;
            DetailsPage.Visibility = Visibility.Collapsed;
            CreatePage.Visibility = Visibility.Collapsed;
            SettingsPage.Visibility = Visibility.Collapsed;
            LogsPage.Visibility = Visibility.Collapsed;

            // Menülerin önceki seçimini temizle.
            OverviewNav.Background =
                System.Windows.Media.Brushes.Transparent;

            MachinesNav.Background =
                System.Windows.Media.Brushes.Transparent;

            CreateNav.Background =
                System.Windows.Media.Brushes.Transparent;

            SettingsNav.Background =
                System.Windows.Media.Brushes.Transparent;

            LogsNav.Background =
                System.Windows.Media.Brushes.Transparent;

            OverviewNav.Foreground =
                System.Windows.Media.Brushes.LightGray;

            MachinesNav.Foreground =
                System.Windows.Media.Brushes.LightGray;

            CreateNav.Foreground =
                System.Windows.Media.Brushes.LightGray;

            SettingsNav.Foreground =
                System.Windows.Media.Brushes.LightGray;

            LogsNav.Foreground =
                System.Windows.Media.Brushes.LightGray;

            // İstenen sayfayı aç.
            switch (page)
            {
                case "overview":
                    OverviewPage.Visibility = Visibility.Visible;
                    OverviewNav.Background =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(32, 47, 76));
                    OverviewNav.Foreground =
                        System.Windows.Media.Brushes.White;
                    break;

                case "machines":
                    MachinesPage.Visibility = Visibility.Visible;
                    MachinesNav.Background =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(32, 47, 76));
                    MachinesNav.Foreground =
                        System.Windows.Media.Brushes.White;
                    break;

                case "details":
                    DetailsPage.Visibility = Visibility.Visible;
                    break;

                case "create":
                    CreatePage.Visibility = Visibility.Visible;
                    CreateNav.Background =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(32, 47, 76));
                    CreateNav.Foreground =
                        System.Windows.Media.Brushes.White;
                    break;

                case "settings":
                    SettingsPage.Visibility = Visibility.Visible;
                    SettingsNav.Background =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(32, 47, 76));
                    SettingsNav.Foreground =
                        System.Windows.Media.Brushes.White;
                    break;

                case "logs":
                    LogsPage.Visibility = Visibility.Visible;
                    LogsNav.Background =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(32, 47, 76));
                    LogsNav.Foreground =
                        System.Windows.Media.Brushes.White;
                    break;

                default:
                    OverviewPage.Visibility = Visibility.Visible;
                    page = "overview";
                    break;
            }

            currentPage = page;

            System.Diagnostics.Debug.WriteLine(
                $"Aktif sayfa: {currentPage}");
        }

        // MENÜ BUTONLARI

        private void OverviewNav_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowPage("overview");
        }

        private void MachinesNav_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowPage("machines");
        }

        private void CreateNav_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowPage("create");
        }

        private void SettingsNav_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowPage("settings");
        }

        private void LogsNav_Click(
            object sender,
            RoutedEventArgs e)
        {
            ShowPage("logs");
        }

        // MAKİNE SEÇİMİ

        private void VmList_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (VmList.SelectedItem is VirtualMachine vm)
            {
                OpenDetails(vm);
            }
        }

        private void VmListAll_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (VmListAll.SelectedItem is VirtualMachine vm)
            {
                OpenDetails(vm);
            }
        }

        // MAKİNE DETAYLARI

        private void OpenDetails(VirtualMachine vm)
        {
            DetailName.Text = vm.Name;

            DetailSubtitle.Text =
                $"{vm.Profile} • Yapılandırma ayrıntıları";

            DetailProfile.Text =
                string.IsNullOrWhiteSpace(vm.Profile)
                    ? "Belirtilmemiş"
                    : vm.Profile;

            DetailGraphics.Text =
                string.IsNullOrWhiteSpace(vm.Graphics)
                    ? "Belirtilmemiş"
                    : vm.Graphics;

            DetailResolution.Text =
                string.IsNullOrWhiteSpace(vm.Resolution)
                    ? "Belirtilmemiş"
                    : vm.Resolution;

            DetailCpu.Text = vm.CpuDisplay;

            DetailMemory.Text = vm.MemoryDisplay;

            DetailDisk.Text =
                string.IsNullOrWhiteSpace(vm.Disk)
                    ? "Belirtilmemiş"
                    : vm.Disk;

            DetailAudio.Text =
                vm.AudioEnabled ? "Etkin" : "Devre dışı";

            DetailNetwork.Text =
                vm.NetworkEnabled ? "Etkin" : "Devre dışı";

            DetailPath.Text = vm.FolderPath;

            ShowPage("details");
        }
    }
}
