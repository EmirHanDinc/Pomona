using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>
    /// Pomona'nın indirdiği bileşen paketini, bu sürümle denenmiş pakete yükseltir veya
    /// öncekine döndürür. Başka kurulumlara (WSM, elle kurulum) dokunmaz.
    /// </summary>
    public class ComponentUpdateViewModel : ViewModelBase
    {
        private readonly RuntimeInstaller installer;
        private readonly string source;
        private readonly bool managed;
        private readonly Func<bool> anyRunning;
        private readonly Func<string, bool> confirm;
        private readonly AppLog log;
        private bool isRunning;
        private string status = "";

        public ComponentUpdateViewModel(
            RuntimeInstaller installer, string source, bool managed,
            Func<bool> anyRunning, Func<string, bool> confirm, AppLog log)
        {
            this.installer = installer;
            this.source = source;
            this.managed = managed;
            this.anyRunning = anyRunning;
            this.confirm = confirm;
            this.log = log;

            UpdateCommand = new RelayCommand(async _ => await UpdateAsync(), _ => !isRunning && CanUpdate);
            RollbackCommand = new RelayCommand(_ => Rollback(), _ => !isRunning && CanRollback);
        }

        public RelayCommand UpdateCommand { get; }
        public RelayCommand RollbackCommand { get; }

        /// <summary>Daha yeni bir denenmiş paket var mı?</summary>
        public bool CanUpdate =>
            managed && installer.CurrentVersion is string current &&
            string.CompareOrdinal(installer.Package.Version, current) > 0;

        public bool CanRollback => managed && installer.PreviousVersion != null;

        public string Description =>
            !managed
                ? L.F("Bileşenler {0} üzerinden kullanılıyor; Pomona onları güncellemez.", source)
                : L.F("Kurulu paket: {0} · Pomona'nın denediği paket: ", installer.CurrentVersion ?? L.T("yok")) +
                  installer.Package.Version + (CanUpdate ? "" : L.T(" (güncel)"));

        public string Status
        {
            get => status;
            private set => Set(ref status, value);
        }

        public async Task UpdateAsync()
        {
            if (isRunning || !CanUpdate || Blocked())
                return;

            RuntimePackage package = installer.Package;
            bool downloaded = installer.IsInstalled(package.Version);

            if (!confirm(downloaded
                    ? L.F("{0} paketine geçilsin mi?", package.Version)
                    : L.F("{0} ({1} MB) indirilip kurulsun mu?\n\nŞu anki paket silinmez; sorun olursa geri dönebilirsiniz.", package.FileName, package.Size >> 20)))
            {
                return;
            }

            isRunning = true;

            try
            {
                if (downloaded)
                    installer.Activate(package.Version);
                else
                    await installer.InstallAsync(package, new Progress<string>(text => { if (isRunning) Status = text; }),
                        CancellationToken.None);

                Finish(L.F("{0} paketine geçildi. Pomona'yı kapatıp yeniden açın.", package.Version));
            }
            catch (Exception ex) when (
                ex is HttpRequestException or IOException or InvalidDataException or
                    UnauthorizedAccessException or OperationCanceledException)
            {
                Finish(L.T("Güncellenemedi, eski paket kullanılmaya devam ediyor: ") + ex.Message);
            }
        }

        public void Rollback()
        {
            if (isRunning || !CanRollback || Blocked())
                return;

            string previous = installer.PreviousVersion!;

            if (!confirm(L.F("{0} paketine dönülsün mü?", previous)))
                return;

            try
            {
                installer.Activate(previous);
                Finish(L.F("{0} paketine dönüldü. Pomona'yı kapatıp yeniden açın.", previous));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Finish(L.T("Geri dönülemedi: ") + ex.Message);
            }
        }

        private bool Blocked()
        {
            if (!anyRunning())
                return false;

            Status = L.T("Önce çalışan sanal makineleri kapatın.");
            return true;
        }

        private void Finish(string message)
        {
            isRunning = false;
            Status = message;
            log.Info(L.T("Bileşenler"), message);
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(CanUpdate));
            OnPropertyChanged(nameof(CanRollback));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
