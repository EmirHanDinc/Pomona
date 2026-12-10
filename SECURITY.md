# Güvenlik

## Açık bildirme

Güvenlik açığını **herkese açık bir kayıtta (issue) anlatmayın.**

Deponun [Security sekmesindeki](https://github.com/EmirHanDinc/Pomona/security) **Report a vulnerability** düğmesiyle özel olarak bildirin. Düğme görünmüyorsa, ayrıntı yazmadan "güvenlik bildirimi için iletişim istiyorum" diye bir kayıt açın.

Şunları ekleyin: Pomona sürümü, Windows sürümü, açığı yeniden üretme adımları ve neye yol açtığı. Parola, anahtar veya kişisel dosya göndermeyin.

Pomona tek kişinin geliştirdiği bir projedir; yanıt süresi garanti edilmez.

## Desteklenen sürümler

Düzeltmeler yalnızca [son sürüme](https://github.com/EmirHanDinc/Pomona/releases/latest) gelir.

## Kapsam

Pomona'nın kendi kodu ve kurulum dosyası. [reims-vgpu / reims-ctl](https://github.com/steelbrain/reims-vgpu), QEMU, macOS veya Windows'taki açıklar ilgili projeye bildirilmelidir.

## İndirdiğiniz dosyayı doğrulama

Kurulum dosyası henüz dijital olarak imzalı değildir. Yalnızca bu deponun sürüm sayfasından indirin ve özeti sürüm notlarındaki SHA-256 ile karşılaştırın:

```powershell
Get-FileHash .\Pomona-Setup-*.exe
```

---

## English

**Do not describe a vulnerability in a public issue.** Report it privately with **Report a vulnerability** on the [Security tab](https://github.com/EmirHanDinc/Pomona/security). If the button is missing, open an issue asking for a private contact, without details.

Include the Pomona and Windows versions, steps to reproduce and the impact. Do not send passwords, keys or personal files. This is a one-person project, so no response time is guaranteed.

Only the latest release receives fixes. Issues in reims-vgpu / reims-ctl, QEMU, macOS or Windows belong to those projects.

The installer is not code-signed yet: download it only from this repository's releases page and compare its SHA-256 with the one in the release notes.
