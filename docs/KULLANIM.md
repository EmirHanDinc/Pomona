# Kullanım ve sorun giderme

## İlk makine

1. **Bu Bilgisayar** ekranında kırmızı madde olmadığını denetleyin.
2. **Yeni Makine** ekranında macOS sürümünü, bellek ve disk boyutunu seçin; **Makineyi Oluştur**'a basın.
3. Makineyi başlatın. Açılan macOS Kurtarma ekranında:
   1. Disk İzlencesi'nde en büyük sanal diski (`QEMU HARDDISK` veya `QEMU NVMe`) **APFS** olarak silin.
   2. Disk İzlencesi'ni kapatıp **macOS'i yeniden yükle**'yi seçin.
4. Kurulum bitince makinenin **Yönetim** sekmesinden **Installer'ı Çıkar**'a basın.

## Makine penceresi

Makineyi Pomona'dan başlattığınızda Pomona küçülür ve makine penceresinin üstünde bir denetim çubuğu açılır: **Yeniden Başlat**, **Kapat**, **Gücü Kes**, **Pomona'yı göster**, **Küçült**, **Tam ekran**.

- **Klavye ve fare:** Pencereye tıkladığınızda klavye makineye geçer; Alt+Tab ve Windows tuşu da macOS'e gider. Windows'a geri almak için **Ctrl+Alt+Win** tuşlarına birlikte basın.
- **Tam ekran:** Çubuk gizlenir. İmleci ekranın üst ortasına götürüp kısa bir an bekleyince çıkar.
- **Çubuğu istemiyorsanız:** Ayarlar → *Makine başlayınca Pomona'yı küçült ve makine penceresine denetim çubuğu ekle* seçeneğini kapatın.
- Çubuk yalnızca Pomona'dan başlatılan makineye eklenir.

**Kapat** macOS'ten kapanmasını ister; ekranda onay vermeniz gerekebilir. Giriş ekranındayken istek dikkate alınmayabilir; giriş yapıp kapatın. **Gücü Kes** fişi çekmek gibidir: kaydedilmemiş veriler kaybolur, disk bozulabilir. Yalnızca makine yanıt vermiyorsa kullanın.

## Yedek ve anlık görüntü

İkisi de makinenin **Yönetim** sekmesindedir ve makine **durmuşken** açıktır.

| | Neyi kapsar | Ne zaman |
|---|---|---|
| **Yedek** | Makine klasörünün tarihli kopyası (installer hariç) | Düzenli olarak, mümkünse başka bir diske |
| **Anlık görüntü** | Yalnızca sanal disk, aynı dosyanın içinde | macOS güncellemesi gibi bir değişiklikten hemen önce |

Anlık görüntü yedeğin yerini tutmaz: disk dosyası bozulursa o da gider. Yedeği geri yüklemek için **Sanal Makineler → Yedekten Geri Yükle**; yedek klasörü değişmez, yeni bir makine oluşur.

Pomona ile hiç yedeklenmemiş veya 30 gündür yedeklenmemiş makinede bir hatırlatma görünür.

## Hız

- Makinenin **Performans** sekmesi, makineyi en az 5 dakika kullanıp kapattığınızda bir rapor ve öneri çıkarır.
- Sanal diski SSD üzerinde tutun.
- Windows'a yeterince bellek bırakın; makineye gereğinden fazla bellek vermek takılmayı artırır.
- macOS içinde: Sistem Ayarları → Erişilebilirlik → Ekran → **Saydamlığı Azalt** ve **Hareketi Azalt**.

## Sorun giderme

| Belirti | Ne yapmalı |
|---|---|
| "Windows Hypervisor Platform kapalı" | *Windows özelliklerini aç veya kapat* bölümünden açıp bilgisayarı yeniden başlatın. Açılmıyorsa BIOS/UEFI'de sanallaştırmayı açın. |
| "Vulkan sürücüsü bulunamadı" | Ekran kartı sürücüsünü üreticinin sitesinden güncelleyin. O zamana kadar grafik olarak `vmware-svga` seçilebilir (3B hızlandırma olmaz). |
| Makine "Çalışıyor" ama pencere yok | WSM kuruluysa pencereyi ekran dışında tutabiliyor. Saatin yanındaki simgesinden WSM'den tamamen çıkın, makineyi kapatıp yeniden başlatın. |
| Klavye Windows'a dönmüyor | **Ctrl+Alt+Win** |
| Tam ekranda görüntü küçük kalıyor | macOS giriş ekranında olabiliyor; giriş yaptıktan sonra ekranı doldurur. |
| Kurtarma ekranı tekrar tekrar açılıyor | Kurulum bittiyse **Yönetim** sekmesinden installer'ı çıkarın. |
| Başlatırken "yalnızca … GB yer kaldı" sorusu | Makinenin bulunduğu sürücüde yer açın. Yer tamamen biterse macOS'in dosya sistemi bozulabilir. |
| Disk bozulmuş olabilir | Makine kapalıyken **Yönetim → Diski Denetle** (hiçbir şeyi değiştirmez). Sorun varsa yedekten geri yükleyin. |
| Windows SmartScreen uyarısı | Kurulum dosyası henüz imzalı değil: **Ek bilgi → Yine de çalıştır**. İsterseniz SHA-256 özetini sürüm sayfasıyla karşılaştırın. |

## Hata bildirme

1. **Günlükler → Hata Raporu Hazırla** ile raporu oluşturun. Kullanıcı adınız ve bilgisayar adınız gizlenir; paylaşmadan önce yine de dosyaya bakın.
2. [Bir kayıt açın](https://github.com/EmirHanDinc/Pomona/issues): ne yaparken ne olduğu, ekran görüntüsü ve rapor.

Güvenlik açıklarını herkese açık kayıtta anlatmayın: [SECURITY.md](../SECURITY.md).

## Diski büyütme

1. Makineyi kapatın ve önce yedek alın.
2. Makinenin **Yönetim** sekmesinde **Diski Büyüt** bölümüne yeni boyutu GB olarak yazın. Disk küçültülemez.
3. Makineyi başlatın, macOS'ta **Terminal**'i açıp sırayla yazın:
   - `diskutil list` — "Apple_APFS Container" satırının adını bulun (genelde `disk0s2`).
   - `diskutil repairDisk disk0` — sorulunca `y`.
   - `diskutil apfs resizeContainer disk0s2 0`

## İndirilen imajlar ve bildirim alanı

- **Ayarlar → İndirilen macOS imajları** listesinden artık gerekmeyen kurulum dosyalarını silebilirsiniz. Bir makineye takılı imaj silinmez.
- Saat yanındaki Pomona simgesine sağ tıklayarak makine başlatıp kapatabilirsiniz. Pencereyi kapatınca programın orada kalmasını isterseniz Ayarlar'dan açın.

## Duraklatma, kısayol ve hazır ayarlar

- **Duraklat** makineyi olduğu yerde dondurur; bellek ayrılmış kalır, **Devam Et** ile sürer. Duraklatılan makine kapatma isteğini işleyemez; önce devam ettirin.
- Ayrıntılar > Yönetim > **Masaüstüne Kısayol Oluştur**: kısayol Pomona'yı açar ve makineyi başlatır.
- Yeni Makine sayfasındaki **Hafif / Dengeli / Performans** yalnızca işlemci ve belleği ayarlar.
- **Ekran sayısı** (1–4) yalnızca reims-vgpu grafiğinde geçerlidir.
- **SSH portu** yazarsanız `127.0.0.1` üzerindeki o port macOS'e yönlendirilir. macOS'te Sistem Ayarları > Genel > Paylaşma > **Uzaktan Oturum Açma** açık olmalıdır.

## Otomatik yedek

Ayarlar > **Otomatik Yedek** bölümünden sıklığı ve hedef klasörü seçip kaydedin. Pomona açıkken (bildirim alanında da olabilir) süresi gelen ve **durmuş** makineler yedeklenir. Eski yedekler silinmez; hedefteki boş yeri takip edin. Başarısız olan bir yedek, Pomona yeniden açılana kadar tekrar denenmez.

## Makineler arası ağ

Makinelerin yalnızca birbirini görmesi için, her makinede (makine durmuşken) Ayrıntılar > Yönetim bölümünde:

1. **Makineler arası ağ** seçeneğini açın.
2. İnternete de kapalı olsun istiyorsanız **Ağ** seçeneğini kapatın.
3. **Ayarları Kaydet** ve makineleri başlatın.

Bu ağda adres dağıtan bir sunucu yoktur: macOS kendine `169.254.x.x` adresi verir. Dosya paylaşımı için macOS'te Sistem Ayarları > Genel > Paylaşma > **Dosya Paylaşımı**'nı açın; diğer makine Finder'da **Ağ** altında veya `bilgisayar-adı.local` ile bulunur.

Bağlantıyı Pomona taşır: Pomona kapanırsa makineler birbirini görmez, yeniden açınca kendiliğinden bağlanır. Trafik `127.0.0.1` dışına çıkmaz. Başka fiziksel bilgisayarlar bu ağa katılamaz.
