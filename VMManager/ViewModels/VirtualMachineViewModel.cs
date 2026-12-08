using VMManager.Models;
using VMManager.Services;

namespace VMManager.ViewModels
{
    public class VirtualMachineViewModel : ViewModelBase
    {
        private VmState state;
        private int? pid;
        private VmOperation? operation;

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
            VmState.Running => "ÇALIŞIYOR",
            VmState.Stopped => "DURDU",
            VmState.Error => "HATA",
            _ => "BİLİNMİYOR"
        };

        public string StateDetail => State switch
        {
            VmState.Running => pid is int id ? $"Çalışıyor (PID {id})" : "Çalışıyor",
            VmState.Stopped => "Durdu",
            VmState.Error => LoadError ?? "Hata",
            _ => "Doğrulanamadı: reims-ctl bu klasör için durum bildirmiyor"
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
            string.IsNullOrWhiteSpace(value) ? "Belirtilmemiş" : value;

        private string Toggle(bool enabled) =>
            !Model.HasConfig ? "Bilinmiyor" : enabled ? "Etkin" : "Devre dışı";
    }
}
