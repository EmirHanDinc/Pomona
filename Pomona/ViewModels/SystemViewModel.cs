using System;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>"Bu Bilgisayar" sayfası: uyumluluk denetimi ve öneriler.</summary>
    public class SystemViewModel : ViewModelBase
    {
        private readonly Func<Task<HostSpecs>> probe;
        private readonly AppLog log;

        private HostReport? report;
        private bool isChecking;
        private string status = "";

        public SystemViewModel(
            Func<Task<HostSpecs>> probe, Action<MachineSuggestion> apply, AppLog log)
        {
            this.probe = probe;
            this.log = log;

            RefreshCommand = new RelayCommand(_ => _ = RefreshAsync(), _ => !IsChecking);
            ApplyCommand = new RelayCommand(
                _ => apply(Report!.Suggestion),
                _ => Report != null);
        }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand ApplyCommand { get; }

        public HostReport? Report
        {
            get => report;
            private set => Set(ref report, value);
        }

        public bool IsChecking
        {
            get => isChecking;
            private set => Set(ref isChecking, value);
        }

        public string Status
        {
            get => status;
            private set => Set(ref status, value);
        }

        public async Task RefreshAsync()
        {
            if (IsChecking)
                return;

            IsChecking = true;
            Status = L.T("Bilgisayar denetleniyor…");

            try
            {
                Report = HostAdvisor.Assess(await probe());
                Status = "";
            }
            catch (Exception ex)
            {
                log.Warn(L.T("Uyumluluk"), L.T("Denetim yapılamadı: ") + ex.Message);
                Status = L.T("Denetim yapılamadı: ") + ex.Message;
            }
            finally
            {
                IsChecking = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }
}
