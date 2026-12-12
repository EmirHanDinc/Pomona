<div align="center">

<img src="docs/banner.svg" alt="Pomona" width="100%">

<br>

[![Son sürüm](https://img.shields.io/github/v/release/EmirHanDinc/Pomona?label=s%C3%BCr%C3%BCm&color=5b7cff)](https://github.com/EmirHanDinc/Pomona/releases/latest)
[![İndirme](https://img.shields.io/github/downloads/EmirHanDinc/Pomona/total?label=indirme&color=7a3fc4)](https://github.com/EmirHanDinc/Pomona/releases)
![Windows 11](https://img.shields.io/badge/Windows%2011-x64-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
[![Lisans: MIT](https://img.shields.io/badge/lisans-MIT-green)](LICENSE)

**Komut satırı yazmadan macOS sanal makinesi kurun, başlatın ve yönetin.**

<sub>Pomona, Roma mitolojisinde meyve bahçelerinin tanrıçasıdır. Önceki adı: VM Manager.</sub>

[⬇️ **Kurulum dosyasını indir**](https://github.com/EmirHanDinc/Pomona/releases/latest) · [🐞 Hata bildir](https://github.com/EmirHanDinc/Pomona/issues) · [📝 Sürüm notları](CHANGELOG.md)

*A desktop manager for macOS virtual machines on Windows, built on [reims-vgpu](https://github.com/steelbrain/reims-vgpu). The interface is available in English and Turkish.*

</div>

> [!WARNING]
> **Erken sürüm.** Şimdiye kadar tek bir bilgisayarda (Intel + NVIDIA dizüstü, Windows 11) geliştirilip denendi.
> Sizin bilgisayarınızdaki sonuç — çalışsa da çalışmasa da — bizim için çok değerli: [bir kayıt açın](https://github.com/EmirHanDinc/Pomona/issues).

![Genel Bakış ekranı](docs/images/genel-bakis.png)

## ✨ Neler yapıyor?

| | |
|---|---|
| 🧭 **İlk açılışta hazırlık** | Bilgisayarınızı denetler, eksik bileşenleri tek onayla indirip kurar. |
| 🍎 **macOS seçimi** | Tahoe, Sequoia, Sonoma, Ventura veya en yeni sürüm; kurtarma imajı Apple'dan indirilir. |
| ▶️ **Tek tıkla yönetim** | Başlat, durdur, yeniden başlat; durum ve kaynak kullanımı kartlarda. |
| 🖥️ **Donanım uyumluluğu** | İşlemci, bellek, disk, ekran kartı ve sanallaştırma desteği; size uygun ayar önerisi. |
| 🗂️ **Anlık görüntü ve yedek** | Anlık görüntü alma, yedekleme, geri yükleme ve klonlama. |
| 💽 **Disk ve imajlar** | Sanal diski büyütme; indirilen macOS imajlarını görüp silme. |
| 🐧 **Linux ve Windows** | Kendi ISO'nuzdan (ya da otomatik indirilen Ubuntu, Debian, Alpine, Windows deneme ISO'sundan) WHPX hızlandırmalı makine. |
| 🔔 **Bildirim alanı** | Pencereyi açmadan başlatıp kapatma; makine kapanınca bildirim. |
| ⏸️ **Duraklat ve kısayol** | Çalışan makineyi dondurup sürdürme; makineyi masaüstünden doğrudan başlatma. |
| 🕒 **Otomatik yedek** | Her gün, haftada veya ayda bir; durmuş makineler yedeklenir. |
| 🎛️ **Hazır ayarlar** | Hafif, Dengeli, Performans; birden çok ekran (1–4) ve SSH portu. |
| 🔗 **Makineler arası ağ** | Bu bilgisayardaki makineler, internete açılmadan da birbirini görür. |
| 🔍 **Mevcut makineleri bulma** | reims-ctl ile daha önce oluşturduğunuz makineleri tarayıp listeler. |
| 📖 **Kurulum rehberi** | macOS kurulumunu adım adım anlatır; bitince installer'ı çıkarmayı hatırlatır. |
| 🪟 **Makine denetim çubuğu** | Başlıksız makine penceresi; kapatma, yeniden başlatma ve otomatik gizlenen çubuklu tam ekran. |
| 🌍 **Türkçe ve İngilizce** | Windows dilinize göre açılır; Ayarlar'dan değiştirilebilir. |
| 🌗 **Koyu ve açık tema** | Windows 11'e yakışan sade arayüz. |

## 📸 Ekran görüntüleri

<table>
  <tr>
    <td width="50%"><img src="docs/images/yeni-makine.png" alt="Yeni Makine ekranı"><p align="center"><b>Yeni makine</b></p></td>
    <td width="50%"><img src="docs/images/genel-bakis-acik.png" alt="Açık tema"><p align="center"><b>Açık tema</b></p></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="docs/images/bu-bilgisayar.png" alt="Bu Bilgisayar ekranı"><p align="center"><b>Bu Bilgisayar: uyumluluk raporu</b></p></td>
    <td width="50%" valign="top"><img src="docs/images/kurulum.png" alt="İlk kurulum ekranı"><p align="center"><b>İlk açılış denetimi</b></p></td>
  </tr>
</table>

<sub>Görüntülerdeki makineler ve donanım bilgileri örnek veridir.</sub>

## 💻 Gereksinimler

| | Gerekli |
|---|---|
| İşletim sistemi | Windows 11, 64 bit |
| İşlemci | x86-64, **AVX2** destekli; BIOS/UEFI'de sanallaştırma açık |
| Bellek | En az **8 GB** (16 GB ve üzeri önerilir) |
| Disk | macOS için onlarca GB boş alan |
| Ekran kartı | Vulkan destekli sürücü |
| İnternet | İlk kurulumda yaklaşık **340 MB** bileşen indirmesi, ardından macOS indirmesi |

Ayrıca .NET veya Visual C++ paketi kurmanız gerekmez. Grafik katmanı hakkında bilinen durumlar için [reims-vgpu belgelerine](https://github.com/steelbrain/reims-vgpu) bakın; AMD ekran kartları Pomona ile henüz denenmedi.

## 🚀 Kurulum

1. [Son sürümden](https://github.com/EmirHanDinc/Pomona/releases/latest) `Pomona-Setup-x.y.z.exe` dosyasını indirip çalıştırın. Yönetici izni istemez.
2. Dosya henüz dijital olarak imzalanmadığı için Windows SmartScreen uyarı gösterebilir: **Ek bilgi → Yine de çalıştır**. İsterseniz indirdiğiniz dosyanın SHA-256 özetini sürüm sayfasındakiyle karşılaştırın:
   ```powershell
   Get-FileHash .\Pomona-Setup-*.exe
   ```
3. Program ilk açılışta bilgisayarınızı denetler. **Kuruluma Devam Et** dediğinizde eksikleri hazırlar:
   - *Windows Hiper Yönetici Platformu* kapalıysa açar (yönetici onayı ister, yeniden başlatma gerekebilir),
   - [reims-vgpu](https://github.com/steelbrain/reims-vgpu) projesinin resmî Windows paketini indirir ve SHA-256 özetini doğrular.
4. **Yeni Makine** ekranından macOS sürümünü seçin. Makine açılınca macOS kurulumunu kendi penceresinde tamamlayın; bittiğinde **Yönetim** sekmesinden installer'ı çıkarın.

## 🔄 Güncellemeler

Pomona açılışta GitHub'daki son sürümü sorar ve yenisi varsa kenar çubuğunda **Güncelle** düğmesini gösterir. Düğmeye basmadan hiçbir şey indirilmez. Bastığınızda kurulum dosyası indirilir, SHA-256 özeti doğrulanır, sessizce kurulur ve Pomona yeniden açılır; çalışan bir makine veya süren bir işlem varken güncellenmez. Denetimi **Ayarlar** ekranından kapatabilirsiniz. 0.7.1 ve önceki sürümlerden geçerken kurulum dosyasını bir kez elle indirmeniz gerekir.

## 🩺 Sorun mu var?

Adım adım anlatım ve sık karşılaşılan sorunlar: **[Kullanım ve sorun giderme](docs/KULLANIM.md)**.

**Makine "Çalışıyor" görünüyor ama pencere yok.** WSM kuruluysa makine penceresini ekran dışında tutabiliyor. Saatin yanındaki simgesinden WSM'den tamamen çıkın, makineyi kapatıp yeniden başlatın.

**Başka bir hata.** [Kayıt açarken](https://github.com/EmirHanDinc/Pomona/issues) şunları ekleyin:

- ne yaparken ne olduğu, mümkünse ekran görüntüsü,
- **Günlükler → Hata Raporu Hazırla** ile oluşturduğunuz dosya.

> [!IMPORTANT]
> Rapor hiçbir yere kendiliğinden gönderilmez. Kullanıcı adınız, klasörünüz ve bilgisayar adınız gizlenir; yine de paylaşmadan önce dosyaya bir göz atın.

## 🛠️ Kaynaktan derleme

[.NET 10 SDK](https://dotnet.microsoft.com/download) gerekir.

```powershell
dotnet run --project Pomona/Pomona.csproj
```

Kurulum dosyasını üretmek için [Inno Setup 6](https://jrsoftware.org/isinfo.php) de gerekir:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

Testler (gerçek sanal makinelere ve ağa dokunmaz):

```powershell
dotnet run --project tests/Pomona.Tests
```

## 🧩 Nasıl çalışıyor?

Pomona bir arayüzdür. Sanallaştırma ve grafik işini [**steelbrain/reims-vgpu**](https://github.com/steelbrain/reims-vgpu) yapar: program onun `reims-ctl` aracını ve QEMU'sunu ayrı süreçler olarak çalıştırır. Bu bileşenler kurulum dosyasının içinde dağıtılmaz; ilk açılışta projenin kendi sürümlerinden indirilir ve kendi lisanslarına tabidir. Bu projeye ve QEMU geliştiricilerine teşekkürler. 🙏

## ⚖️ Lisans ve yasal not

Pomona [MIT lisansı](LICENSE) ile sunulur.

macOS, Apple Inc.'in tescilli markasıdır. Bu proje Apple ile bağlantılı değildir ve macOS dağıtmaz. Apple'ın yazılım lisans sözleşmesi macOS'un Apple olmayan donanımda çalıştırılmasını kısıtlar; kendi kullanımınızın bu sözleşmeye ve bulunduğunuz yerin yasalarına uygunluğu sizin sorumluluğunuzdadır.
