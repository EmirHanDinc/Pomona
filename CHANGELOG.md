# Sürüm notları

## 0.7.1

- Bilgisayar denetimi: Vulkan sürücüsü kayıtlı değilken artık "Vulkan sürücüsü kurulu" denmiyor.

*English: the compatibility check no longer reports Vulkan as installed when no Vulkan driver is registered.*

## 0.7.0

- Makine ekranı denetim çubuğu: Pomona'dan başlatılan makinenin penceresi başlıksız açılır, üstünde Yeniden Başlat, Kapat, Gücü Kes, Küçült ve Tam ekran düğmeleri bulunur; tam ekranda çubuk gizlenir ve imleç üst ortaya gelince çıkar; Pomona simge durumuna küçülür (Ayarlar'dan kapatılabilir).
- Yedek hatırlatması: Pomona ile hiç yedeklenmemiş veya 30 gündür yedeklenmemiş makinenin kartında ve sayfasında not görünür.

*English: control bar on the machine window with full screen; reminder for machines with no recent backup.*

## 0.6.0

- Disk alanı uyarısı: makinenin bulunduğu sürücüde 10 GB'tan az yer kaldıysa makine başlatılmadan önce sorulur.
- Disk sağlığı denetimi: Makine ekranındaki **Diski Denetle**, kapalı makinenin qcow2 diskini bozulmaya karşı denetler; hiçbir şeyi onarmaz veya değiştirmez.
- Yedek doğrulama: yedekle birlikte her dosyanın SHA-256 özeti kaydedilir; geri yüklemeden önce karşılaştırılır, değişen veya eksik dosya varsa sorulur. Eski yedekler eskisi gibi geri yüklenir.

*English: low disk space warning, read-only disk health check and SHA-256 verification of backups before restore.*

## 0.5.0

- Çalışan makine koruması: makine çalışırken Windows kapatılır veya yeniden başlatılırsa uyarır ve bekletir, bilgisayar boşta uykuya geçmez (Ayarlar'dan kapatılabilir). Pomona açıkken geçerlidir.
- Disk bağlantısı NVMe'ye geçirilirken önce diskin anlık görüntüsü alınır (qcow2); alınamazsa hiçbir ayar değişmez.
- Performans raporu: Pomona açıkken makine kullanılıp kapatıldığında işlemci, bellek ve grafik ölçümleri raporlanır; önceki oturumla yan yana gösterilir.
- Otomatik iyileştirme: rapora göre vCPU, bellek ve disk bağlantısı tek tıkla ayarlanır ve geri alınabilir. İstenirse vCPU ve bellek makine kapanınca kendiliğinden uygulanır (varsayılan kapalı).
- Makine ekranında **Performans** sekmesi: takılmayı azaltabilecek öneriler (diski NVMe'ye geçirme, vCPU ve bellek, ekran yenileme hızı, pil) ve ekran kartı seçimi
- Hızlı ve yavaş çekirdekli işlemcilerde önerilen vCPU sayısı hızlı çekirdeklere göre hesaplanır

*English: new Performance tab with stutter-reducing suggestions and graphics card selection.*

## 0.4.0

- **İngilizce arayüz:** program ve kurulum dosyası artık Türkçe ve İngilizce. Windows dili Türkçe değilse İngilizce açılır; **Ayarlar → Dil · Language** ile değiştirilir
- Makine ekranında adım adım **macOS kurulum rehberi** ve kurulum bitince installer'ı çıkarma düğmesi
- Makine kartında macOS sürümü ve installer takılıysa uyarısı
- Makine oluştururken yüzdeli ilerleme çubuğu

*English: the app and installer are now available in English; macOS install guide, macOS version on machine cards and a progress bar while creating.*

## 0.3.0

- Yeni sürüm çıkınca kenar çubuğunda bildirim; indirme sayfası tarayıcıda açılır (Ayarlar'dan kapatılabilir)
- Ayarlar'da bileşen güncelleme ve önceki pakete dönme
- Her gönderimde GitHub üzerinde otomatik derleme ve test

## 0.2.1

- **Hata Raporu Hazırla** düğmesi (Günlükler ekranı): günlükler ve donanım bilgisi, kullanıcı adı ve klasörleri gizlenmiş tek dosyada
- İlk kurulumda artık reims-vgpu'nun en son paketi değil, denenmiş sürümü (2026-12-07.abc5591) indirilir
- Otomatik testler depoya eklendi

## 0.2.0

**VM Manager artık Pomona.**

- Yeni ad, logo ve program simgesi
- 0.1.x kurulumunun üzerine kurulabilir; ayarlar, günlükler, indirilen bileşenler ve sanal makineler korunur

## 0.1.2

İlk herkese açık sürüm.

- macOS sanal makinelerini tarama, listeleme, başlatma ve durdurma
- Yeni makine oluşturma: macOS sürümü seçimi ve Apple'dan indirme
- İlk açılışta uyumluluk denetimi ve eksik bileşenlerin tek onayla kurulması
- "Bu Bilgisayar" ekranı: donanım raporu ve ayar önerileri
- Makine yönetimi: ayarlar, installer takma/çıkarma, anlık görüntü, yedek, klon
- Koyu ve açık tema, günlük ekranı
- Makine penceresi ekran dışında kalırsa uyarı
