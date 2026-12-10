using System;
using Pomona.Models;
using Pomona.Services;

namespace Pomona.ViewModels
{
    public class VirtualMachineViewModel : ViewModelBase
    {
        private VmState state;
        private int? pid;
        private VmOperation? operation;
        private DateTime? lastBackup;

        public VirtualMachineViewModel(VirtualMachine model)
        {
            Model = model;
            Apply(null);
        }

        public VirtualMachine Model { get; }

        public string Name => Model.Name;
        public string FolderPath => Model.FolderPath;
        public string CpuDisplay => Model.CpuDisplay;
        public string MemoryDisplay => Model.MemoryDisplay;
        public string DiskDisplay => Model.DiskDisplay;
        public string ProfileDisplay => Or(Model.Profile);
        public string GraphicsDisplay => Or(Model.Graphics);
        public string ResolutionDisplay => Or(Model.Resolution);
        public string AudioDisplay => Toggle(Model.AudioEnabled);
        public string NetworkDisplay => Toggle(Model.NetworkEnabled);
        public string? LoadError => Model.LoadError;
        public string SystemDisplay => Model.MacVersion ?? "macOS";
        public bool HasInstaller => Model.Installer.Length > 0;

        /// <summary>Pomona ile alınan son yedek.</summary>
        public DateTime? LastBackup
        {
            get => lastBackup;
            set
            {
                lastBackup = value;
                OnPropertyChanged(nameof(BackupReminder));
            }
        }

        public string? BackupReminder => BackupHistory.Reminder(lastBackup, DateTime.Now);

        /// <summary>İmaj takılıyken gösterilen kurulum adımları (reims-vgpu belgelerine göre).</summary>
        public string InstallGuide
        {
            get
            {
                bool offline = Model.Installer.Contains("offline-installer", System.StringComparison.OrdinalIgnoreCase);

                return L.T("1. Makineyi başlatın; macOS Kurtarma ekranı açılır ve önce dil sorar.\n2. Disk İzlencesi'nde sanal makinenin en büyük diskini (QEMU HARDDISK veya QEMU NVMe) APFS olarak silip Disk İzlencesi'ni kapatın. Bilgisayarınızdaki dosyalara dokunulmaz.\n") +
                       (offline
                           ? L.T("3. Terminal'i açıp şunu yazın: sh /Volumes/Installer/install-macos.sh\n")
                           : L.T("3. \"macOS'i Yeniden Yükle\" seçeneğini seçin (internet gerekir).\n")) +
                       L.T("4. Kurulum bitip masaüstü açıldığında aşağıdaki düğmeyle installer'ı çıkarın.");
            }
        }

        /// <summary>reims-ctl'in bildirdiği ad; komutlar bu adla çalışır.</summary>
        public string? ReimsName { get; private set; }

        public int? Pid => pid;

        public string? OperationText => operation?.Text;
        public bool IsBusy => operation != null;
        public bool CanCancelWait => operation?.IsWaitingForShutdown == true;

        public bool CanStart => !IsBusy && ReimsName != null && State == VmState.Stopped;
        public bool CanStop => !IsBusy && ReimsName != null && State == VmState.Running;

        // Kapanma beklenirken de güç kesilebilir.
        public bool CanForceStop =>
            ReimsName != null && State == VmState.Running &&
            (!IsBusy || CanCancelWait);

        public void SetOperation(VmOperation? value)
        {
            operation = value;
            OnPropertyChanged(nameof(OperationText));
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanCancelWait));
        }

        public VmState State
        {
            get => state;
            private set
            {
                if (Set(ref state, value))
                {
                    OnPropertyChanged(nameof(StateText));
                    OnPropertyChanged(nameof(StateDetail));
                }
            }
        }

        public string StateText => State switch
        {
            VmState.Running => L.T("ÇALIŞIYOR"),
            VmState.Stopped => L.T("DURDU"),
            VmState.Error => L.T("HATA"),
            _ => L.T("BİLİNMİYOR")
        };

        public string StateDetail => State switch
        {
            VmState.Running => pid is int id ? L.F("Çalışıyor (PID {0})", id) : L.T("Çalışıyor"),
            VmState.Stopped => L.T("Durdu"),
            VmState.Error => LoadError ?? L.T("Hata"),
            _ => L.T("Doğrulanamadı: reims-ctl bu klasör için durum bildirmiyor")
        };

        /// <summary>null: reims-ctl bu makine için bilgi vermedi.</summary>
        public void Apply(VmRuntimeStatus? status)
        {
            ReimsName = status?.Name;

            if (pid != status?.Pid)
            {
                pid = status?.Pid;
                OnPropertyChanged(nameof(StateDetail));
            }

            State = LoadError != null
                ? VmState.Error
                : status?.State ?? VmState.Unknown;
        }

        private static string Or(string value) =>
            string.IsNullOrWhiteSpace(value) ? L.T("Belirtilmemiş") : value;

        private string Toggle(bool enabled) =>
            !Model.HasConfig ? L.T("Bilinmiyor") : enabled ? L.T("Etkin") : L.T("Devre dışı");
    }
}
