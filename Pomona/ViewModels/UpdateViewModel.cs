using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Kenar çubuğundaki "güncelle" düğmesi.</summary>
    public class UpdateViewModel : ViewModelBase
    {
        private readonly Func<Task<AppUpdate?>>? check;
        private readonly Action<Uri>? open;
        private readonly Func<AppUpdate, IProgress<int>, Task>? install;
        private AppUpdate? update;
        private int? percent;
        private bool installing;

        /// <param name="install">İndirip kurar; verilmezse (kurulu olmayan kopya) yayın sayfası açılır.</param>
        public UpdateViewModel(
            Func<Task<AppUpdate?>>? check = null, Action<Uri>? open = null,
            Func<AppUpdate, IProgress<int>, Task>? install = null)
        {
            this.check = check;
            this.open = open;
            this.install = install;
            OpenCommand = new RelayCommand(async _ => await UpdateAsync(), _ => update != null && !installing);
        }

        public RelayCommand OpenCommand { get; }

        /// <summary>Şu an güncellenemiyorsa nedeni; yoksa null.</summary>
        public Func<string?>? Blocked { get; set; }

        public Action<string>? Failed { get; set; }

        public bool IsAvailable => update != null;

        private bool CanInstall => install != null && update is { Setup: not null, Sha256: not null };

        public string Text => update == null ? ""
            : installing ? percent is int value && value < 100
                ? L.F("İndiriliyor… %{0}", value)
                : L.T("Kuruluyor…")
            : CanInstall ? L.F("Güncelle: {0}", update.Version) : L.F("Yeni sürüm: {0}", update.Version);

        public string Hint => CanInstall
            ? L.T("İndirip kurar ve Pomona'yı yeniden açar")
            : L.T("İndirme sayfasını tarayıcıda açar");

        public async Task CheckAsync()
        {
            if (check == null || installing)
                return;

            update = await check();
            Changed();
        }

        public async Task UpdateAsync()
        {
            if (update == null || installing)
                return;

            if (!CanInstall)
            {
                open?.Invoke(update.Page);
                return;
            }

            if (Blocked?.Invoke() is string reason)
            {
                Failed?.Invoke(reason);
                return;
            }

            installing = true;
            percent = 0;
            Changed();

            try
            {
                await install!(update, new Progress<int>(value =>
                {
                    percent = value;
                    OnPropertyChanged(nameof(Text));
                }));
            }
            catch (Exception exception) when (
                exception is HttpRequestException or IOException or InvalidDataException or
                    UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or
                    System.ComponentModel.Win32Exception)
            {
                installing = false;
                Changed();
                Failed?.Invoke(L.F("Güncellenemedi: {0}", exception.Message));
            }
        }

        private void Changed()
        {
            OnPropertyChanged(nameof(IsAvailable));
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(Hint));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
