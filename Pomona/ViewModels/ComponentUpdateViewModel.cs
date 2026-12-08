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
                ? $"Bileşenler {source} üzerinden kullanılıyor; Pomona onları güncellemez."
                : $"Kurulu paket: {installer.CurrentVersion ?? "yok"} · Pomona'nın denediği paket: " +
                  installer.Package.Version + (CanUpdate ? "" : " (güncel)");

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
                    ? $"{package.Version} paketine geçilsin mi?"
                    : $"{package.FileName} ({package.Size >> 20} MB) indirilip kurulsun mu?\n\n" +
                      "Şu anki paket silinmez; sorun olursa geri dönebilirsiniz."))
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

                Finish($"{package.Version} paketine geçildi. Pomona'yı kapatıp yeniden açın.");
            }
            catch (Exception ex) when (
                ex is HttpRequestException or IOException or InvalidDataException or
                    UnauthorizedAccessException or OperationCanceledException)
            {
                Finish("Güncellenemedi, eski paket kullanılmaya devam ediyor: " + ex.Message);
            }
        }

        public void Rollback()
        {
            if (isRunning || !CanRollback || Blocked())
                return;

            string previous = installer.PreviousVersion!;

            if (!confirm($"{previous} paketine dönülsün mü?"))
                return;

            try
            {
                installer.Activate(previous);
                Finish($"{previous} paketine dönüldü. Pomona'yı kapatıp yeniden açın.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Finish("Geri dönülemedi: " + ex.Message);
            }
        }

        private bool Blocked()
        {
            if (!anyRunning())
                return false;

            Status = "Önce çalışan sanal makineleri kapatın.";
            return true;
        }

        private void Finish(string message)
        {
            isRunning = false;
            Status = message;
            log.Info("Bileşenler", message);
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(CanUpdate));
            OnPropertyChanged(nameof(CanRollback));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
