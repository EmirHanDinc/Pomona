using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using VMManager.Models;
using VMManager.Services;

namespace VMManager.ViewModels
{
    public enum Page
    {
        Overview,
        Machines,
        Details,
        Create,
        Settings,
        Logs
    }

    public class MainViewModel : ViewModelBase
    {
        private readonly ScanLocationStore locations;
        private readonly VmScanner scanner;
        private readonly IVmStatusSource statusSource;
        private readonly Func<string?> pickFolder;
        private readonly Action<string> showWarning;

        private StatusQueryResult? lastStatus;
        private Task? statusRefresh;
        private bool isScanning;
        private bool rescanRequested;

        private Page currentPage = Page.Overview;
        private VirtualMachineViewModel? selectedMachine;
        private string scanStatus = "Henüz tarama yapılmadı.";
        private string? scanErrors;
        private int totalCount;
        private string totalMemory = "0 GB";
        private string runningCount = "—";
        private string stoppedCount = "—";
        private string infrastructureStatus = "Altyapı durumu henüz doğrulanmadı";
        private bool infrastructureOk;

        public MainViewModel(
            ScanLocationStore locations,
            VmScanner scanner,
            IVmStatusSource statusSource,
            Func<string?> pickFolder,
            Action<string> showWarning)
        {
            this.locations = locations;
            this.scanner = scanner;
            this.statusSource = statusSource;
            this.pickFolder = pickFolder;
            this.showWarning = showWarning;

            NavigateCommand = new RelayCommand(p =>
            {
                if (p is Page page)
                    CurrentPage = page;
            });

            OpenDetailsCommand = new RelayCommand(p =>
            {
                if (p is VirtualMachineViewModel machine)
                {
                    SelectedMachine = machine;
                    CurrentPage = Page.Details;
                }
            });

            ScanCommand = new RelayCommand(_ => _ = ScanAsync(), () => !isScanning);
            AddLocationCommand = new RelayCommand(_ => AddLocation());
        }

        public ObservableCollection<VirtualMachineViewModel> Machines { get; } = new();

        public RelayCommand NavigateCommand { get; }
        public RelayCommand OpenDetailsCommand { get; }
        public RelayCommand ScanCommand { get; }
        public RelayCommand AddLocationCommand { get; }

        public Page CurrentPage
        {
            get => currentPage;
            set => Set(ref currentPage, value);
        }

        public VirtualMachineViewModel? SelectedMachine
        {
            get => selectedMachine;
            private set => Set(ref selectedMachine, value);
        }

        public string ScanStatus
        {
            get => scanStatus;
            private set => Set(ref scanStatus, value);
        }

        public string? ScanErrors
        {
            get => scanErrors;
            private set => Set(ref scanErrors, value);
        }

        public int TotalCount
        {
            get => totalCount;
            private set => Set(ref totalCount, value);
        }

        public string TotalMemory
        {
            get => totalMemory;
            private set => Set(ref totalMemory, value);
        }

        public string RunningCount
        {
            get => runningCount;
            private set => Set(ref runningCount, value);
        }

        public string StoppedCount
        {
            get => stoppedCount;
            private set => Set(ref stoppedCount, value);
        }

        public string InfrastructureStatus
        {
            get => infrastructureStatus;
            private set => Set(ref infrastructureStatus, value);
        }

        public bool InfrastructureOk
        {
            get => infrastructureOk;
            private set => Set(ref infrastructureOk, value);
        }

        public async Task InitializeAsync()
        {
            try
            {
                locations.Load();
            }
            catch (Exception ex)
            {
                showWarning("Kayıtlı konumlar yüklenemedi:\n" + ex.Message);
            }

            await ScanAsync();
        }

        public async Task ScanAsync()
        {
            // Tarama sürerken gelen istek, bitince bir tur daha olarak çalışır.
            if (isScanning)
            {
                rescanRequested = true;
                return;
            }

            isScanning = true;

            try
            {
                do
                {
                    rescanRequested = false;
                    ScanStatus = "Taranıyor…";

                    string[] snapshot = locations.Locations.ToArray();
                    ScanResult result = await Task.Run(() => scanner.Scan(snapshot));

                    Show(result);
                }
                while (rescanRequested);

                await RefreshStatesAsync();
            }
            catch (Exception ex)
            {
                ScanStatus = "Tarama başarısız oldu.";
                showWarning("Tarama sırasında hata oluştu:\n" + ex.Message);
            }
            finally
            {
                isScanning = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>Çalışma durumunu yeniler. Aynı anda tek sorgu çalışır.</summary>
        public Task RefreshStatesAsync()
        {
            if (statusRefresh is { IsCompleted: false })
                return statusRefresh;

            return statusRefresh = QueryStatesAsync();
        }

        private async Task QueryStatesAsync()
        {
            try
            {
                lastStatus = await statusSource.GetStatesAsync();
            }
            catch (Exception ex)
            {
                lastStatus = new StatusQueryResult(
                    new Dictionary<string, VmRuntimeStatus>(), ex.Message);
            }

            ApplyStates();
        }

        private void Show(ScanResult result)
        {
            string? selectedPath = SelectedMachine?.FolderPath;

            Machines.Clear();

            foreach (VirtualMachine vm in result.Machines)
                Machines.Add(new VirtualMachineViewModel(vm));

            ApplyStates();

            if (selectedPath != null)
            {
                SelectedMachine = Machines.FirstOrDefault(m =>
                    m.FolderPath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase));

                if (SelectedMachine == null && CurrentPage == Page.Details)
                    CurrentPage = Page.Machines;
            }

            TotalCount = Machines.Count;
            TotalMemory = $"{Machines.Sum(m => (long)m.Model.MemoryMiB) / 1024.0:0.#} GB";

            ScanStatus = result.Errors.Count == 0
                ? $"{Machines.Count} sanal makine bulundu"
                : $"{Machines.Count} sanal makine bulundu · {result.Errors.Count} okuma sorunu (ayrıntı için üzerine gelin)";

            ScanErrors = result.Errors.Count == 0
                ? null
                : string.Join(Environment.NewLine, result.Errors);
        }

        private void ApplyStates()
        {
            // Sorgu başarısızsa eski durum gösterilmez; her şey "Bilinmiyor" olur.
            bool ok = lastStatus is { Error: null };

            foreach (VirtualMachineViewModel machine in Machines)
            {
                VmRuntimeStatus? status = null;

                if (ok)
                    lastStatus!.ByDirectory.TryGetValue(machine.FolderPath, out status);

                machine.Apply(status);
            }

            RunningCount = ok
                ? Machines.Count(m => m.State == VmState.Running).ToString()
                : "—";

            StoppedCount = ok
                ? Machines.Count(m => m.State == VmState.Stopped).ToString()
                : "—";

            if (lastStatus != null)
            {
                InfrastructureOk = ok;
                InfrastructureStatus = ok
                    ? "reims-ctl bağlantısı çalışıyor"
                    : lastStatus.Error!;
            }
        }

        private void AddLocation()
        {
            string? folder = pickFolder();

            if (folder == null)
                return;

            locations.Add(folder);

            try
            {
                locations.Save();
            }
            catch (Exception ex)
            {
                showWarning("Konumlar kaydedilemedi:\n" + ex.Message);
            }

            _ = ScanAsync();
        }
    }
}
