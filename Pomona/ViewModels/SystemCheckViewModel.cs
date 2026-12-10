using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Ana ekrandaki eksik denetiminin dış bağımlılıkları.</summary>
    public sealed record SystemCheckOptions(
        Func<ComponentSet> Components,
        Func<bool> Hypervisor,
        Func<bool> Vulkan,
        Func<Task<int>> EnableHypervisor,
        Action OpenSetup,
        Action OpenFeatures,
        Action OpenWindowsUpdate);

    public sealed record SystemItem(
        string Name, string Detail, bool Ok,
        string ActionText = "", RelayCommand? Action = null,
        string SecondText = "", RelayCommand? Second = null)
    {
        public bool HasAction => Action != null;
        public bool HasSecond => Second != null;
    }

    /// <summary>Ayarlar'daki "sistem durumu" listesi ve kenar çubuğundaki eksik uyarısı.</summary>
    public class SystemCheckViewModel : ViewModelBase
    {
        private readonly SystemCheckOptions options;
        private string status = "";
        private bool enabling;
        private bool restartNeeded;

        public SystemCheckViewModel(SystemCheckOptions options)
        {
            this.options = options;
            Refresh();
        }

        public ObservableCollection<SystemItem> Items { get; } = new();

        public bool HasMissing => Items.Any(item => !item.Ok);

        public string MissingText => HasMissing
            ? L.F("Eksik: {0}", string.Join(", ", Items.Where(item => !item.Ok).Select(item => item.Name)))
            : "";

        /// <summary>Son açma denemesinin sonucu.</summary>
        public string Status
        {
            get => status;
            private set { status = value; OnPropertyChanged(); }
        }

        public void Refresh()
        {
            ComponentSet set = options.Components();
            var setup = new RelayCommand(_ => options.OpenSetup());

            SystemItem Software(string name, bool ok, string path) => ok
                ? new SystemItem(name, path, true)
                : new SystemItem(name, L.T("Bulunamadı. Kurulum ekranından indirebilirsiniz."), false,
                    L.T("Kurulumu Aç"), setup);

            Items.Clear();
            Items.Add(Software("reims-ctl", set.HasReimsCtl, set.ReimsCtl));
            Items.Add(Software("reims-util", set.HasReimsUtil, set.ReimsUtil));
            Items.Add(Software("QEMU", set.HasQemu, set.QemuSystem));

            Items.Add(options.Hypervisor()
                ? new SystemItem("Windows Hypervisor Platform", L.T("Açık."), true)
                : new SystemItem("Windows Hypervisor Platform",
                    restartNeeded
                        ? L.T("Windows özelliği açıldı: bilgisayarı yeniden başlatın.")
                        : L.T("Kapalı. Açtıktan sonra Windows'u yeniden başlatın; yine kapalıysa BIOS'ta sanallaştırmayı açın."),
                    false,
                    L.T("Aç"), new RelayCommand(async _ => await EnableAsync(), _ => !enabling && !restartNeeded),
                    L.T("Windows Özellikleri"), new RelayCommand(_ => options.OpenFeatures())));

            Items.Add(options.Vulkan()
                ? new SystemItem(L.T("Vulkan ekran sürücüsü"), L.T("Bulundu."), true)
                : new SystemItem(L.T("Vulkan ekran sürücüsü"),
                    L.T("Bulunamadı. Ekran kartı sürücünüzü güncelleyin."), false,
                    "Windows Update", new RelayCommand(_ => options.OpenWindowsUpdate())));

            OnPropertyChanged(nameof(HasMissing));
            OnPropertyChanged(nameof(MissingText));
        }

        public async Task EnableAsync()
        {
            if (enabling)
                return;

            enabling = true;
            Status = L.T("Windows özelliği açılıyor…");

            try
            {
                int code = await options.EnableHypervisor();

                // 3010 = başarılı, yeniden başlatma gerekli.
                restartNeeded = code is 0 or 3010;
                Status = restartNeeded
                    ? L.T("Windows özelliği açıldı: bilgisayarı yeniden başlatın.")
                    : SetupViewModel.DismFailure(code);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                // Kullanıcı yönetici iznini reddetti veya dism başlatılamadı.
                Status = L.F("Windows özelliği açılamadı: {0}", exception.Message);
            }
            finally
            {
                enabling = false;
                Refresh();
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }
}
