using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Pomona.Services;
using Pomona.ViewModels;

// Testler yalnızca geçici klasörde ve sahte veriyle çalışır: gerçek sanal makinelere,
// ayarlara, kayıt defterine ve ağa dokunmaz. Çıkış kodu başarısız test sayısıdır.

int passed = 0, failed = 0;
string temp = Path.Combine(Path.GetTempPath(), "pomona-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);

void Check(string name, bool ok)
{
    if (ok)
    {
        passed++;
        return;
    }

    failed++;
    Console.WriteLine("BAŞARISIZ: " + name);
}

string Folder(string name) => Directory.CreateDirectory(Path.Combine(temp, name)).FullName;

try
{
    // --- Makine adları ---
    Check("geçerli ad", VmNames.Problem("macos-1", Array.Empty<string>(), Path.Combine(temp, "yok")) == null);
    Check("boşluklu ad reddedilir", !VmNames.IsValid("mac os"));
    Check("tire ile başlayan ad reddedilir", !VmNames.IsValid("-mac"));
    Check("yedek adı reddedilir", VmNames.Problem("mac-backup", Array.Empty<string>(), "yok") != null);
    Check("var olan ad reddedilir", VmNames.Problem("Mac", new[] { "mac" }, "yok") != null);

    // --- Veri klasörü: eski adla kullanılan klasör taşınmadan sürer ---
    string local = Folder("local");
    Check("yeni kurulum Pomona klasörü", AppPaths.DataFolder(local) == Path.Combine(local, "Pomona"));
    Directory.CreateDirectory(Path.Combine(local, "VMManager"));
    Check("eski kullanıcı eski klasörde kalır", AppPaths.DataFolder(local) == Path.Combine(local, "VMManager"));
    Directory.CreateDirectory(Path.Combine(local, "Pomona"));
    Check("ikisi de varsa Pomona", AppPaths.DataFolder(local) == Path.Combine(local, "Pomona"));

    // --- Ayarlar ---
    string settingsFile = Path.Combine(temp, "settings.json");
    new SettingsStore(settingsFile).Save(new AppSettings { LightTheme = true, CompatibilityAccepted = true });
    AppSettings read = new SettingsStore(settingsFile).Load().Current;
    Check("ayarlar geri okunur", read.LightTheme && read.CompatibilityAccepted && read.ScanOnStartup);
    File.WriteAllText(settingsFile, "{bozuk");
    SettingsStore broken = new SettingsStore(settingsFile).Load();
    Check("bozuk ayar dosyası varsayılana döner", broken.LoadError != null && !broken.Current.LightTheme);

    // --- Öneriler ve uyumluluk ---
    Check("işlemci önerisi 2..8", HostAdvisor.SuggestCpus(2) == 2 && HostAdvisor.SuggestCpus(12) == 6 &&
                                  HostAdvisor.SuggestCpus(64) == 8);
    Check("bellek önerisi", HostAdvisor.SuggestMemory(31.8) == 12 && HostAdvisor.SuggestMemory(64) == 16);

    HostSpecs Specs(bool avx2, bool hypervisor) => new("İşlemci", true, avx2, 26100,
        new Pomona.Services.HostInfo(12, 31.8, 20, 200), hypervisor, true,
        Array.Empty<GpuInfo>(), Array.Empty<string>());

    Check("AVX2 yoksa kurulum engellenir", !HostAdvisor.Assess(Specs(false, true)).CanInstall);
    Check("düzeltilebilir eksik engellemez", HostAdvisor.Assess(Specs(true, false)).CanInstall);

    // --- Bileşen paketi ---
    RuntimePackage tested = RuntimeInstaller.Tested;
    Check("sabit paket resmî proje sayfasından",
        tested.Url.AbsoluteUri.StartsWith(RuntimeInstaller.ProjectPage + "/releases/download/" + tested.Version + "/"));
    Check("sabit paketin özeti ve boyutu dolu", tested.Sha256.Length == 64 && tested.Size > 100_000_000);

    byte[] Zip(params string[] files)
    {
        var memory = new MemoryStream();

        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry("paket/" + file).Open());
                writer.Write(file);
            }
        }

        return memory.ToArray();
    }

    byte[] good = Zip("bin/reims-ctl.exe", "bin/reims-util.exe",
        "qemu/bin/qemu-system-x86_64.exe", "qemu/bin/qemu-img.exe");

    RuntimePackage Package(byte[] zip, string? sha = null) => new("t1", "t1.zip",
        new Uri("https://example.invalid/t1.zip"), zip.Length, sha ?? Convert.ToHexString(SHA256.HashData(zip)));

    var locator = new ComponentLocator(Folder("kurulum"), Folder("profil"));
    bool Empty() => !Directory.Exists(locator.RuntimeRoot) ||
                    !Directory.EnumerateFileSystemEntries(locator.RuntimeRoot).Any();

    async Task<SetupViewModel> Prepare(byte[] zip, RuntimePackage package, bool answer)
    {
        var viewModel = new SetupViewModel(new SetupOptions(locator.Find, () => true, () => true,
            new RuntimeInstaller(new HttpClient(new Fixed(zip)), locator.RuntimeRoot, package), _ => answer));
        await viewModel.InstallAsync();
        return viewModel;
    }

    SetupViewModel refused = await Prepare(good, Package(good), false);
    Check("onay verilmezse kurulmaz", Empty() && !refused.SoftwareReady);

    SetupViewModel wrong = await Prepare(good, Package(good, new string('0', 64)), true);
    Check("özeti tutmayan paket kurulmaz", Empty() && wrong.Status.Contains("SHA-256"));

    byte[] partial = Zip("bin/reims-ctl.exe");
    SetupViewModel missing = await Prepare(partial, Package(partial), true);
    Check("eksik paket kurulmaz", Empty() && !missing.SoftwareReady);

    SetupViewModel installed = await Prepare(good, Package(good), true);
    Check("doğru paket kurulur", installed.SoftwareReady && locator.Find().IsComplete);

    // --- Bileşen güncelleme ve geri dönme ---
    var updater = new RuntimeInstaller(new HttpClient(new Fixed(good)), locator.RuntimeRoot,
        Package(good) with { Version = "t2" });
    bool running = true;
    var components = new ComponentUpdateViewModel(updater, "Pomona paketi", true,
        () => running, _ => true, new AppLog());
    Check("güncelleme görünür", components.CanUpdate && !components.CanRollback);
    await components.UpdateAsync();
    Check("makine çalışırken güncellenmez", updater.CurrentVersion == "t1");
    running = false;
    await components.UpdateAsync();
    Check("yeni pakete geçilir, eskisi saklanır", updater.CurrentVersion == "t2" && updater.PreviousVersion == "t1");
    components.Rollback();
    Check("önceki pakete dönülür", updater.CurrentVersion == "t1" && updater.PreviousVersion == "t2");
    await components.UpdateAsync();
    Check("indirilmiş pakete yeniden geçilir", updater.CurrentVersion == "t2");
    Check("başka kurulumda güncelleme yok",
        !new ComponentUpdateViewModel(updater, "WSM kurulumu", false, () => false, _ => true, new AppLog()).CanRollback);

    // --- Yeni sürüm denetimi ---
    string Release(string tag, string page = "https://github.com/EmirHanDinc/Pomona/releases/tag/x") =>
        "{\"tag_name\":\"" + tag + "\",\"html_url\":\"" + page + "\"}";
    var installedVersion = new Version(0, 3, 0, 0);
    Check("yeni sürüm bildirilir", UpdateChecker.Parse(Release("v0.3.1"), installedVersion)?.Version == new Version(0, 3, 1));
    Check("aynı veya eski sürüm bildirilmez", UpdateChecker.Parse(Release("v0.3.0"), installedVersion) == null &&
                                              UpdateChecker.Parse(Release("v0.2.9"), installedVersion) == null);
    Check("yabancı adres açılmaz", UpdateChecker.Parse(Release("v9.0.0", "https://example.invalid/x"), installedVersion) == null);
    Check("bozuk yanıt yok sayılır", UpdateChecker.Parse("<html>", installedVersion) == null &&
                                     UpdateChecker.Parse("{}", installedVersion) == null);
    var updates = new UpdateViewModel(() => Task.FromResult(UpdateChecker.Parse(Release("v1.0.0"), installedVersion)));
    await updates.CheckAsync();
    Check("düğme metni", updates.IsAvailable && updates.Text.Contains("1.0.0"));

    // --- Hata raporu: kişisel bilgiler gizlenir ---
    var identity = new Identity(@"C:\Users\ayse", "ayse", "EV-PC");
    string clean = ErrorReport.Redact(
        @"C:\Users\ayse\vms C:/Users/Ayse/x C:\\Users\\ayse\\y D:\Users\Mehmet Ali\z ayse@ornek.com ayse ev-pc ayseli",
        identity);
    Check("rapor: yol, ad, bilgisayar ve e-posta gizlenir",
        !clean.Contains("Mehmet") && !clean.Contains("ornek.com") && !clean.Contains("ev-pc") &&
        !clean.Replace("ayseli", "").Contains("ayse", StringComparison.OrdinalIgnoreCase));
    Check("rapor: başka kelimeler bozulmaz", clean.Contains("ayseli") && clean.Contains(@"%USERPROFILE%\vms"));

    string reportFile = Path.Combine(temp, "rapor.txt");
    var log = new AppLog();
    log.Error("deneme", "ILK-KAYIT " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    var logs = new LogsViewModel(log, () => Array.Empty<VirtualMachineViewModel>(), _ => { },
        new ReportOptions(_ => reportFile, () => Task.FromResult(Specs(true, true)), _ => { }));
    await logs.ReportAsync();
    string report = File.ReadAllText(reportFile);
    Check("rapor dosyası günlük ve donanımı içerir",
        report.Contains("ILK-KAYIT %USERPROFILE%") && report.Contains("Bellek"));

    // --- Tarama ---
    string machines = Folder("makineler");
    string machine = Directory.CreateDirectory(Path.Combine(machines, "deneme")).FullName;
    File.WriteAllText(Path.Combine(machine, "vm.toml"),
        "name = \"deneme\"\ncpus = 4\nmemory_mib = 8192\ndisk = \"disk.qcow2\"\n");
    ScanResult scan = new VmScanner().Scan(new[] { machines });
    Check("makine bulunur", scan.Machines.Count == 1 && scan.Errors.Count == 0);
}
finally
{
    Directory.Delete(temp, recursive: true);
}

Console.WriteLine($"Başarılı: {passed}, başarısız: {failed}");
return failed;

/// <summary>Her isteğe aynı baytları döndürür; ağa çıkılmaz.</summary>
sealed class Fixed(byte[] content) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
}
