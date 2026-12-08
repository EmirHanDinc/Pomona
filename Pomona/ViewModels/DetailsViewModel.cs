using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Detay sayfasının salt okunur içeriği ve canlı kullanım değerleri.</summary>
    public class DetailsViewModel : ViewModelBase
    {
        private readonly Action<string> showWarning;

        private VirtualMachineViewModel? machine;
        private VmDetails? details;
        private int loadVersion;

        private int? sampledPid;
        private ProcessSample? previous;
        private long previousStamp;
        private string cpuUsage = "—";
        private string memoryUsage = "—";
        private string uptime = "—";

        public DetailsViewModel(Action<string> showWarning)
        {
            this.showWarning = showWarning;

            RefreshCommand = new RelayCommand(_ => _ = LoadAsync(), _ => machine != null);

            OpenFolderCommand = new RelayCommand(
                _ => OpenDirectory(machine?.FolderPath), _ => machine != null);

            OpenLogsCommand = new RelayCommand(
                _ => OpenDirectory(details?.LogDirectory), _ => details?.LogDirectory != null);
        }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand OpenFolderCommand { get; }
        public RelayCommand OpenLogsCommand { get; }

        public IReadOnlyList<DetailSection>? Sections => details?.Sections;
        public string ConfigText => details?.ConfigText ?? "";
        public string LogTitle => details?.LogTitle ?? L.T("GÜNLÜK");
        public string LogText => details?.LogText ?? "";

        public string CpuUsage
        {
            get => cpuUsage;
            private set => Set(ref cpuUsage, value);
        }

        public string MemoryUsage
        {
            get => memoryUsage;
            private set => Set(ref memoryUsage, value);
        }

        public string Uptime
        {
            get => uptime;
            private set => Set(ref uptime, value);
        }

        public Task Show(VirtualMachineViewModel? value)
        {
            // Yeniden taramada aynı makine gelirse eski içerik yenisi okunana dek kalır.
            bool sameFolder = machine != null && value != null &&
                machine.FolderPath.Equals(value.FolderPath, StringComparison.OrdinalIgnoreCase);

            machine = value;

            if (!sameFolder)
            {
                Apply(null);
                ResetUsage();
            }

            return LoadAsync();
        }

        /// <summary>QEMU sürecinden kullanım değerlerini okur.</summary>
        public void Sample()
        {
            if (machine?.Pid is not int pid || machine.State != Models.VmState.Running)
            {
                ResetUsage();
                return;
            }

            if (pid != sampledPid)
            {
                ResetUsage();
                sampledPid = pid;
            }

            ProcessSample? current = ProcessUsage.Read(pid);

            if (current == null)
            {
                ResetUsage();
                return;
            }

            MemoryUsage = $"{current.WorkingSetBytes / (double)(1L << 30):0.0} GB";

            TimeSpan up = DateTime.Now - current.StartTime;
            Uptime = L.F("{0} sa {1} dk", (int)up.TotalHours, up.Minutes);

            if (previous == null)
            {
                CpuUsage = L.T("Ölçülüyor…");
            }
            else
            {
                TimeSpan elapsed = Stopwatch.GetElapsedTime(previousStamp);

                // Çok kısa aralık yanıltıcı sonuç verir.
                if (elapsed < TimeSpan.FromSeconds(1))
                    return;

                double share = (current.CpuTime - previous.CpuTime).TotalMilliseconds /
                    (elapsed.TotalMilliseconds * Environment.ProcessorCount);

                CpuUsage = $"%{Math.Clamp(share * 100, 0, 100):0}";
            }

            previous = current;
            previousStamp = Stopwatch.GetTimestamp();
        }

        private void ResetUsage()
        {
            sampledPid = null;
            previous = null;
            CpuUsage = "—";
            MemoryUsage = "—";
            Uptime = "—";
        }

        private async Task LoadAsync()
        {
            int version = ++loadVersion;
            Models.VirtualMachine? model = machine?.Model;

            if (model == null)
                return;

            try
            {
                VmDetails loaded = await Task.Run(() => VmDetailsReader.Read(model));

                // Bu arada başka bir makine seçilmiş olabilir.
                if (version == loadVersion)
                    Apply(loaded);
            }
            catch (Exception ex)
            {
                showWarning(L.F("{0}: ayrıntılar okunamadı.\n{1}", model.Name, ex.Message));
            }
        }

        private void Apply(VmDetails? value)
        {
            details = value;
            OnPropertyChanged(nameof(Sections));
            OnPropertyChanged(nameof(ConfigText));
            OnPropertyChanged(nameof(LogTitle));
            OnPropertyChanged(nameof(LogText));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private void OpenDirectory(string? path)
        {
            // Yalnızca klasör açılır; dosya yolu asla çalıştırılmaz.
            if (path == null || !Directory.Exists(path))
            {
                showWarning(L.T("Klasör bulunamadı."));
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(
                    Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar)
                {
                    UseShellExecute = true
                });
            }
            catch (Win32Exception ex)
            {
                showWarning(L.T("Klasör açılamadı:\n") + ex.Message);
            }
        }
    }
}
