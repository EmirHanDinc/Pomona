using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using VMManager.Services;

namespace VMManager.ViewModels
{
    public record ComponentRow(string Name, string Detail, bool Ok, bool Required)
    {
        public string State => Ok ? "Hazır" : Required ? "Eksik" : "Uyarı";
    }

    public record SetupOptions(
        Func<ComponentSet> Find,
        Func<bool> HypervisorReady,
        Func<bool> VulkanPresent,
        RuntimeInstaller Installer,
        Func<string, bool> Confirm);

    /// <summary>İlk açılış: bileşenleri denetler, eksikleri kurar.</summary>
    public class SetupViewModel : ViewModelBase
    {
        private readonly SetupOptions options;
        private CancellationTokenSource? cancellation;
        private IReadOnlyList<ComponentRow> components = Array.Empty<ComponentRow>();
        private string status = "";
        private bool isRunning;
        private bool softwareReady;
        private bool hypervisorReady;

        public SetupViewModel(SetupOptions options)
        {
            this.options = options;

            InstallCommand = new RelayCommand(async _ => await InstallAsync(), _ => !IsRunning && !SoftwareReady);
            EnableHypervisorCommand = new RelayCommand(
                async _ => await EnableHypervisorAsync(), _ => !IsRunning && !HypervisorReady);
            RecheckCommand = new RelayCommand(_ => Check(), _ => !IsRunning);
            CancelCommand = new RelayCommand(_ => cancellation?.Cancel(), _ => cancellation is not null);
            ContinueCommand = new RelayCommand(
                _ => Completed?.Invoke(this, EventArgs.Empty), _ => !IsRunning && SoftwareReady);

            Check();
        }

        /// <summary>Kullanıcı "Programı Aç" dediğinde.</summary>
        public event EventHandler? Completed;

        public ICommand InstallCommand { get; }
        public ICommand EnableHypervisorCommand { get; }
        public ICommand RecheckCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand ContinueCommand { get; }

        public IReadOnlyList<ComponentRow> Components
        {
            get => components;
            private set => Set(ref components, value);
        }

        public string Status
        {
            get => status;
            private set => Set(ref status, value);
        }

        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                Set(ref isRunning, value);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>reims-ctl, reims-util ve QEMU var mı?</summary>
        public bool SoftwareReady
        {
            get => softwareReady;
            private set => Set(ref softwareReady, value);
        }

        public bool HypervisorReady
        {
            get => hypervisorReady;
            private set => Set(ref hypervisorReady, value);
        }

        public bool EverythingReady => SoftwareReady && HypervisorReady;

        public void Check()
        {
            ComponentSet set = options.Find();
            HypervisorReady = options.HypervisorReady();
            SoftwareReady = set.IsComplete;
            bool vulkan = options.VulkanPresent();

            Components = new[]
            {
                Row("reims-ctl", set.HasReimsCtl, set.Source, set.ReimsCtl),
                Row("reims-util", set.HasReimsUtil, set.Source, set.ReimsUtil),
                Row("QEMU", set.HasQemu, set.Source, set.QemuSystem),
                new ComponentRow(
                    "Windows Hypervisor Platform",
                    HypervisorReady
                        ? "Açık"
                        : "Kapalı. Sanal makine başlatmak için gerekli; açtıktan sonra Windows yeniden başlatılır.",
                    HypervisorReady, true),
                new ComponentRow(
                    "Vulkan ekran sürücüsü",
                    vulkan ? "Bulundu" : "Bulunamadı. Ekran kartı sürücünüzü güncelleyin.",
                    vulkan, false)
            };

            CommandManager.InvalidateRequerySuggested();
        }

        private static ComponentRow Row(string name, bool ok, string source, string path) =>
            new(name, ok ? $"{source}: {path}" : "Kurulu değil", ok, true);

        public async Task InstallAsync()
        {
            cancellation = new CancellationTokenSource();
            IsRunning = true;
            string result = "";

            try
            {
                Status = "Son sürüm sorgulanıyor…";
                RuntimePackage package = await options.Installer.GetLatestAsync(cancellation.Token);

                if (!options.Confirm(
                        $"{RuntimeInstaller.ProjectPage} projesinden şu paket indirilip kurulacak:\n\n" +
                        $"{package.FileName}\n{package.Size >> 20} MB\n\n" +
                        "İçinde reims-ctl, reims-util ve QEMU var. Devam edilsin mi?"))
                {
                    result = "Kurulum yapılmadı.";
                    return;
                }

                await options.Installer.InstallAsync(
                    package, new Progress<string>(text => { if (IsRunning) Status = text; }), cancellation.Token);

                result = $"Kurulum tamamlandı ({package.Version}).";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                result = "Kurulum iptal edildi.";
            }
            catch (Exception exception) when (
                exception is HttpRequestException or IOException or InvalidDataException or
                    UnauthorizedAccessException or JsonException or KeyNotFoundException or
                    InvalidOperationException or OperationCanceledException)
            {
                result = $"Kurulum başarısız: {exception.Message}";
            }
            finally
            {
                cancellation.Dispose();
                cancellation = null;
                IsRunning = false;
                Status = result;
                Check();
                OnPropertyChanged(nameof(EverythingReady));
            }
        }

        private async Task EnableHypervisorAsync()
        {
            if (!options.Confirm(
                    "Windows'un \"Windows Hypervisor Platform\" özelliği açılacak. Yönetici izni " +
                    "istenir ve sonrasında bilgisayarı yeniden başlatmanız gerekir. Devam edilsin mi?"))
            {
                return;
            }

            IsRunning = true;

            try
            {
                Status = "Windows özelliği açılıyor…";

                using Process? process = Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "dism.exe"),
                    Arguments = "/online /enable-feature /featurename:HypervisorPlatform /all /norestart",
                    UseShellExecute = true,
                    Verb = "runas"
                });

                if (process is null)
                {
                    Status = "Windows özelliği açılamadı.";
                    return;
                }

                await process.WaitForExitAsync();

                // 3010 = başarılı, yeniden başlatma gerekli.
                Status = process.ExitCode is 0 or 3010
                    ? "Özellik açıldı. Bilgisayarı yeniden başlatın."
                    : $"Özellik açılamadı (dism çıkış kodu {process.ExitCode}).";
            }
            catch (Win32Exception exception)
            {
                // Kullanıcı yönetici iznini reddetti.
                Status = $"Windows özelliği açılamadı: {exception.Message}";
            }
            finally
            {
                IsRunning = false;
                Check();
            }
        }
    }
}
