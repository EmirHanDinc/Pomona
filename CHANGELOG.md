# Sürüm notları

## 0.11.2

- Düzeltme: Linux ve Windows makineleri silinemiyordu. Denetim soketi artık makine klasöründe değil geçici klasörde, her başlatmada yeni adla tutuluyor; zorla kapatılan makine sonraki başlatmayı ve silmeyi engellemiyor. Silme, takılan eski soket dosyası yüzünden yarıda kalmıyor.
- Linux ve Windows pencereleri QEMU simgesiyle değil, kendi simgesi ve "Ad — Sistem" başlığıyla açılıyor; Windows 11'de koyu, renkli başlık çubuğu var. Her makinenin görev çubuğu kimliği ayrı: pencereler birbiriyle ve Android emülatörü gibi başka QEMU pencereleriyle birleşmiyor.
- Linux ve Windows makinelerinin adında boşluk kullanılabilir ("Windows 10 Pro" gibi). macOS makineleri için ad kuralı reims-ctl'den geldiği için aynı kaldı (harf, rakam, '-', '_', '.').

*English: Fixed Linux and Windows machines that could not be deleted (control socket now lives in the temp folder with a fresh name per start). Their windows now open with their own icon, a "Name — System" title and a dark colored title bar instead of the QEMU icon, and no longer group with other QEMU windows in the taskbar. Names of Linux and Windows machines can contain spaces; macOS names keep the reims-ctl rule.*

## 0.11.1

- Düzeltme: Windows makineleri açılışta takılıyordu (dört işlemci tam yükte, ekran donuk). Sanal makine ayarı düzeltildi; Windows 10 artık gerçek ISO ile kuruluyor ve açılıyor.
- Windows seçilince sürüm sorulur: Pro (Microsoft'un sayfasından, lisans gerekir) ya da Enterprise (90 gün deneme, otomatik indirilir).

*English: Fixed Windows machines hanging at boot; Windows 10 now installs and starts from a real ISO. Choosing Windows now asks for Pro (from Microsoft's page, license required) or Enterprise (90-day trial, downloaded automatically).*

## 0.11.0

- Linux ve Windows makineleri: kendi ISO'nuzdan kurulan, WHPX ile hızlandırılan makineler ("Linux ve Windows" sayfası). Disk ve ağ için ek sürücü gerekmez; macOS makinelerine dokunulmaz.
- ISO'yu otomatik bul ve indir: Ubuntu, Debian, Alpine ve Windows 10/11 (Microsoft'un 90 günlük değerlendirme sürümü). Güncel sürüm kaynağın kendi listesinden bulunur, boyut gösterilip onay alınır, Linux ISO'ları SHA-256 ile doğrulanır.

- Kenarlıksız tam ekran pencere seçeneği.
- Kapatma bekleme süresi ayarı (0: makine kendisi kapanana kadar bekler).
- OpenCore'u Yenile düğmesi: Mac kimliği ve disk değişmeden OpenCore imajı yeniden yapılır.

*English: Linux and Windows machines from your own ISO, borderless windows, shutdown wait time and an Update OpenCore button. ISOs can be found and downloaded automatically (Ubuntu, Debian, Alpine, Windows evaluation editions).*

## 0.10.0

- Makineler arası ağ: bu bilgisayardaki makineler, dışarıya açılmadan birbirini görebilir. İnternet kapalıyken de çalışır.

*English: a private network between the machines on this computer, with or without internet access.*

## 0.9.0

- Duraklat / devam et: çalışan makine dondurulup kaldığı yerden sürdürülebilir.
- Masaüstü kısayolu: makineyi Pomona üzerinden doğrudan başlatır.
- Zamanlanmış otomatik yedek (varsayılan kapalı; eski yedekler silinmez).
- Birden çok ekran (1–4) ve SSH bağlantı noktası ayarı.
- Yeni makinede hazır ayarlar: Hafif, Dengeli, Performans.

*English: pause and resume, desktop shortcuts, scheduled backups, multiple displays, SSH port forwarding and creation presets.*

## 0.8.0

- Disk büyütme: Yönetim sekmesinden sanal diskin boyutu artırılabilir (makine durmuşken; küçültülemez).
- İndirilen macOS imajları (yarım kalanlar dahil) Ayarlar'da boyutlarıyla listelenir ve silinebilir.
- Bildirim alanı simgesi: pencereyi açmadan makine başlatıp kapatma, makine kapanınca bildirim. "Pencere kapatılınca çalışmaya devam et" seçeneği Ayarlar'dadır (varsayılan kapalı).
- Pomona artık tek kopya açılır; ikinci kez çalıştırınca açık olan pencere öne gelir.
- WSM güncellenip QEMU'nun "current" bağlantısı kaybolduğunda en yeni sürüm klasörü kullanılır.

*English: grow a virtual disk, list and delete downloaded macOS images, a notification-area icon with start/stop and shutdown notifications, single instance, and a fallback when WSM's QEMU link disappears.*

## 0.7.2

- Eksik bileşenler ana ekranın durum alanında yazılır; Ayarlar'daki "Sistem durumu" bölümünden Windows özelliği açılabilir, kurulum ekranına veya Windows Update'e gidilebilir.
- Sanallaştırma kapalı bilgisayarlarda kurulum ekranı artık her açılışta yeniden gelmiyor; yalnızca ilk açılışta veya bileşen eksikken gösteriliyor.
- Program içinden güncelleme: kenar çubuğundaki "Güncelle" düğmesi yeni sürümü indirir, SHA-256 özetini doğrular, kurar ve Pomona'yı yeniden açar. (0.7.1 ve öncesinden bu sürüme son kez tarayıcıdan geçilir.)
- Kurulum ekranı: bileşenler indirilirken yüzde ve ilerleme çubuğu her bileşenin kendi altında görünür.
- Makine başlatılamazsa komut dökümü yerine neden ve yapılacak iş yazılır (döküm "Ayrıntılar" düğmesinde); sanallaştırma kapalıysa başlatma hiç denenmez.
- Windows özelliği açılamazsa hata kodu açıklanır ve elle açma yolu gösterilir.
- Onay, uyarı ve bilgi pencereleri artık programın temasında; eski Windows ileti kutusu kullanılmıyor.
- Makine oluştururken Sanal Makineler sayfasına geçilir; indirme yüzdesi ve kurulum adımları orada görünür.

*English: Pomona now updates itself from the sidebar button; missing components are listed in the status area and in Settings; setup no longer reappears on every start when virtualisation is off; the setup screen shows download progress under each component; confirmation and warning dialogs follow the app theme; creation progress moved to the Virtual Machines page; start and Windows-feature errors are explained in plain language.*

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
