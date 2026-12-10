using System;
using System.Text.RegularExpressions;

namespace Pomona.Services
{
    /// <summary>
    /// reims-ctl ve QEMU'nun İngilizce hata çıktısından sık karşılaşılan nedenleri tanır ve
    /// ne yapılacağını söyler. Tanınmayan hatada null döner.
    /// </summary>
    public static class FailureAdvisor
    {
        public static string NoVirtualization => L.T(
            "Bu bilgisayarda donanım sanallaştırması kullanılamıyor.\n\n\"Windows özelliklerini aç veya kapat\" bölümünden \"Windows Hiper Yönetici Platformu\"nu açıp bilgisayarı yeniden başlatın. Yine olmazsa BIOS/UEFI'de sanallaştırmayı açın. Windows Sandbox veya iç içe sanallaştırması kapalı bir sanal makine içinde macOS çalışmaz.");

        public static string? Explain(string? error)
        {
            if (string.IsNullOrEmpty(error))
                return null;

            // Hızlandırıcı açılamayınca QEMU "No space left on device" da yazar; disk dolu değildir.
            if (Has(error, @"whpx: (WHPX: No accelerator|failed to initialize)"))
                return NoVirtualization;

            if (Has(error, "cannot set up guest memory|Cannot allocate memory|Insufficient system resources|paging file is too small"))
                return L.T("Makineye ayrılan bellek şu an sağlanamıyor.\n\nAçık programları kapatın veya makinenin Yönetim sekmesinden belleği azaltın.");

            if (Has(error, "Failed to (get|lock)[^\\n]*lock|used by another process|Is another process using the image"))
                return L.T("Makinenin disk dosyası başka bir programda açık.\n\nBu makine başka bir araçta çalışıyorsa kapatın; kopyalama veya virüs taraması sürüyorsa bitmesini bekleyin.");

            if (Has(error, "VK_ERROR_|no Vulkan (device|driver|adapter)|Vulkan[^\\n]*(failed|not found)"))
                return L.T("Grafik katmanı Vulkan'ı başlatamadı.\n\nEkran kartı sürücüsünü güncelleyin veya makinenin grafiğini vmware-svga yapın (3B hızlandırma olmaz).");

            if (Has(error, "No space left on device|not enough space on the disk"))
                return L.T("Diskte yer kalmadı.\n\nMakinenin bulunduğu sürücüde yer açıp yeniden deneyin.");

            return null;
        }

        private static bool Has(string text, string pattern) =>
            Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);
    }
}
