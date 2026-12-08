using System;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Kenar çubuğundaki "yeni sürüm" düğmesi.</summary>
    public class UpdateViewModel : ViewModelBase
    {
        private readonly Func<Task<AppUpdate?>>? check;
        private AppUpdate? update;

        public UpdateViewModel(Func<Task<AppUpdate?>>? check = null, Action<Uri>? open = null)
        {
            this.check = check;
            OpenCommand = new RelayCommand(_ => open?.Invoke(update!.Page), _ => update != null);
        }

        public RelayCommand OpenCommand { get; }

        public bool IsAvailable => update != null;

        public string Text => update == null ? "" : L.F("Yeni sürüm: {0}", update.Version);

        public async Task CheckAsync()
        {
            if (check == null)
                return;

            update = await check();
            OnPropertyChanged(nameof(IsAvailable));
            OnPropertyChanged(nameof(Text));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
