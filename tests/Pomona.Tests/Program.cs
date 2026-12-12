using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Pomona.Services;
using Pomona.ViewModels;

// Testler yalnızca geçici klasörde ve sahte veriyle çalışır: gerçek sanal makinelere,
// ayarlara, kayıt defterine ve ağa dokunmaz. Çıkış kodu başarısız test sayısıdır.

// Elle deneme kipi (testler değil): POMONA_WIN=<komut> ile gerçek Pomona klasöründe bir Windows konuğunu yönetir.
if (Environment.GetEnvironmentVariable("POMONA_WIN") is string winCommand)
{
    string[] winArgs = winCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var comps = ComponentLocator.CreateDefault().Find();
    var winRunner = new GuestRunner(comps.QemuSystem, comps.QemuImg) { Display = "none" };
    const string WinName = "win10-deneme";
    GuestStore.Root = Path.Combine(Path.GetTempPath(), "pomona-win");
    string winFolder = GuestStore.FolderOf(WinName);

    async Task<string> Qmp(params string[] lines)
    {
        using var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
        await sock.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(GuestCommand.LiveSocket(winFolder)!));
        using var ns = new System.Net.Sockets.NetworkStream(sock);
        using var rd = new StreamReader(ns); using var wr = new StreamWriter(ns) { AutoFlush = true };
        await rd.ReadLineAsync();
        await wr.WriteAsync("{\"execute\":\"qmp_capabilities\"}\n"); await rd.ReadLineAsync();
        var sb = new System.Text.StringBuilder();
        foreach (string line in lines) { await wr.WriteAsync(line + "\n"); sb.AppendLine(await rd.ReadLineAsync()); }
        return sb.ToString().Trim();
    }

    switch (winArgs[0])
    {
        case "prep":
        {
            var cfg = new GuestConfig { Name = WinName, Os = GuestOs.Windows, Cpus = 4, MemoryMiB = 4096, DiskGiB = 40, Iso = winArgs[1] };
            CommandResult made = await winRunner.CreateFilesAsync(cfg, default);
            Console.WriteLine("olustu: " + made.Success + " " + made.Error);
            CommandResult up = await winRunner.RunAsync(VmAction.Start, WinName, default);
            Console.WriteLine("basladi: " + up.Success + " " + up.Error);
            break;
        }
        case "gui":
        {
            winRunner.Display = "gtk,zoom-to-fit=off";
            var cfg = new GuestConfig { Name = "pencere deneme", Os = Enum.Parse<GuestOs>(winArgs[2]), Cpus = 2, MemoryMiB = 1024, DiskGiB = 2, Iso = winArgs[1] };
            string gf = GuestStore.FolderOf(cfg.Name);
            await winRunner.CreateFilesAsync(cfg, default);
            Console.WriteLine("basladi: " + (await winRunner.RunAsync(VmAction.Start, cfg.Name, default)).Success);
            int gpid = GuestRunner.RunningPid(gf, out _)!.Value;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(14));
            await GuestWindow.StyleAsync(gf, cfg, gpid, cts.Token);
            nint w = GuestWindow.FindWindow(gpid);
            Console.WriteLine("pencere: " + (w != 0) + " baslik='" + (w != 0 ? GuestWindow.CurrentTitle(w) : "") + "' beklenen='" + GuestWindow.Title(cfg) + "' simge=" + (w != 0 && GuestWindow.BigIcon(w) != 0));
            foreach (var os in new[] { GuestOs.Linux, GuestOs.Windows })
            {
                using var bmp = GuestWindow.CreateIcon(os, 256).ToBitmap();
                bmp.Save(Path.Combine(Path.GetTempPath(), "pomona-icon-" + os + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            await winRunner.RunAsync(VmAction.ForceStop, cfg.Name, default);
            await winRunner.ManageAsync(new[] { "delete", cfg.Name, "-y" });
            Console.WriteLine("temizlendi: " + !Directory.Exists(gf));
            break;
        }
        case "start":
            { var st = await winRunner.RunAsync(VmAction.Start, WinName, default); Console.WriteLine("basladi: " + st.Success + " " + st.Error); }
            break;
        case "key":
            foreach (string k in winArgs[1].Split(','))
            {
                string keys = string.Join(",", k.Split('+').Select(q => "{\"type\":\"qcode\",\"data\":\"" + q + "\"}"));
                Console.WriteLine(await Qmp("{\"execute\":\"send-key\",\"arguments\":{\"keys\":[" + keys + "]}}"));
                await Task.Delay(300);
            }
            break;
        case "spam":
            for (int i = 0; i < int.Parse(winArgs[1]); i++)
            {
                await Qmp("{\"execute\":\"send-key\",\"arguments\":{\"keys\":[{\"type\":\"qcode\",\"data\":\"spc\"}]}}");
                await Task.Delay(500);
            }
            break;
        case "click":
        {
            int x = int.Parse(winArgs[1]) * 32767 / 1024, y = int.Parse(winArgs[2]) * 32767 / 768;
            string move = "{\"execute\":\"input-send-event\",\"arguments\":{\"events\":[{\"type\":\"abs\",\"data\":{\"axis\":\"x\",\"value\":" + x + "}},{\"type\":\"abs\",\"data\":{\"axis\":\"y\",\"value\":" + y + "}}]}}";
            await Qmp(move);
            await Qmp("{\"execute\":\"input-send-event\",\"arguments\":{\"events\":[{\"type\":\"btn\",\"data\":{\"button\":\"left\",\"down\":true}}]}}");
            await Qmp("{\"execute\":\"input-send-event\",\"arguments\":{\"events\":[{\"type\":\"btn\",\"data\":{\"button\":\"left\",\"down\":false}}]}}");
            break;
        }
        case "type":
            foreach (char c in string.Join(" ", winArgs.Skip(1)))
            {
                string q = char.IsLetterOrDigit(c) ? c.ToString().ToLowerInvariant() : c switch { ' ' => "spc", '.' => "dot", '\\' => "backslash", '-' => "minus", ':' => "shift+semicolon", _ => "" };
                if (q.Length == 0) continue;
                string keys = string.Join(",", q.Split('+').Select(z => "{\"type\":\"qcode\",\"data\":\"" + z + "\"}"));
                await Qmp("{\"execute\":\"send-key\",\"arguments\":{\"keys\":[" + (char.IsUpper(c) ? "{\"type\":\"qcode\",\"data\":\"shift\"}," : "") + keys + "]}}");
                await Task.Delay(120);
            }
            break;
        case "shot":
            Console.WriteLine(await Qmp("{\"execute\":\"screendump\",\"arguments\":{\"filename\":\"" + winArgs[1].Replace("\\", "/") + "\"}}"));
            break;
        case "socktest":
        {
            string p = Path.Combine(winArgs.Length > 1 ? winArgs[1] : winFolder, "probe.sock");
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            using var server = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
            server.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(p)); server.Listen(1);
            using var cl = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
            await cl.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(p));
            Console.WriteLine("probe connect ok");
            cl.Close(); server.Close();
            try { File.Delete(p); Console.WriteLine("probe delete ok " + File.Exists(p)); } catch (Exception e) { Console.WriteLine("probe delete: " + e.Message); }
            break;
        }
        case "qs":
        {
            int? qpid = GuestRunner.RunningPid(winFolder, out bool unv);
            Console.WriteLine("pid " + qpid + " unverified " + unv + " sock " + GuestCommand.LiveSocket(winFolder));
            Console.WriteLine(await QmpClient.ExecuteAsync(winFolder, "query-status", qpid));
            break;
        }
        case "status":
        {
            Console.WriteLine(await Qmp("{\"execute\":\"query-status\"}"));
            break;
        }
        case "stop":
            Console.WriteLine("durdu: " + (await winRunner.RunAsync(VmAction.ForceStop, WinName, default)).Success);
            break;
    }

    return 0;
}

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

static string SourceFolder([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

string Folder(string name) => Directory.CreateDirectory(Path.Combine(temp, name)).FullName;

try
{
    L.Use("tr");

    // --- Vulkan: yükleyici tek başına yetmez ---
    Check("sürücü kaydı yoksa Vulkan yok", !HostChecks.VulkanUsable(true, new object?[] { null, "", Array.Empty<string>() }));
    Check("kayıtlı sürücü Vulkan sayılır", HostChecks.VulkanUsable(true, new object?[] { null, new[] { @"C:\x\nv-vk64.json" } }));
    Check("yükleyici yoksa Vulkan yok", !HostChecks.VulkanUsable(false, new object?[] { @"C:\x\igvk64.json" }));

    // --- Onay penceresi: başlık ve gövde ---
    Check("ilk paragraf başlık olur", Pomona.Views.PromptWindow.Split("Silinsin mi?\r\n\r\nAyrıntı") == ("Silinsin mi?", "Ayrıntı"));
    Check("uzun tek paragraf gövdede kalır", Pomona.Views.PromptWindow.Split(new string('a', 200)).Heading == "");

    // --- Hata açıklamaları ---
    Check("whpx hatası disk dolu sanılmaz", FailureAdvisor.Explain("qemu: -accel whpx: WHPX: No accelerator found, hr=00000000\nqemu: -accel whpx: failed to initialize whpx: No space left on device") == FailureAdvisor.NoVirtualization);
    Check("tanınmayan hata açıklanmaz", FailureAdvisor.Explain("-device 'virtio-sound-pci' -display none: bad option") == null);
    Check("dism kodu onaltılık yazılır", SetupViewModel.DismFailure(-2146498511).Contains("0x800F0831"));

    // --- Makine adları ---
    Check("geçerli ad", VmNames.Problem("macos-1", Array.Empty<string>(), Path.Combine(temp, "yok")) == null);
    Check("boşluklu ad reddedilir", !VmNames.IsValid("mac os"));
    Check("konuk pencere başlığı ad ve sistemi içerir", GuestWindow.Title(new GuestConfig { Name = "Win 10", Os = GuestOs.Windows }) == "Win 10 — Windows" &&
        GuestWindow.Title(new GuestConfig { Name = "Pengu", Os = GuestOs.Linux }) == "Pengu — Linux");
    Check("her makinenin görev çubuğu kimliği ayrı", GuestWindow.AppId(@"C:\m\a") != GuestWindow.AppId(@"C:\m\b") &&
        GuestWindow.AppId(@"C:\M\A") == GuestWindow.AppId(@"C:\m\a") && GuestWindow.AppId(@"C:\m\a").StartsWith("Pomona.Guest."));
    Check("başlık rengi RGB'den BGR'ye çevrilir", GuestWindow.ToColorRef(0x112233) == 0x332211);
    Check("işletim sistemi simgesi istenen boyutta çizilir",
        GuestWindow.CreateIcon(GuestOs.Linux, 32).Width == 32 && GuestWindow.CreateIcon(GuestOs.Windows, 16).Height == 16);
    Check("Linux ve Windows makinesinde boşluklu ad olur", VmNames.IsValidGuest("Windows 10 Pro") &&
        VmNames.Problem("Windows 10 Pro", Array.Empty<string>(), Path.Combine(temp, "yok"), guest: true) == null);
    Check("konuk adı boşlukla başlayamaz veya bitemez", !VmNames.IsValidGuest(" Win") && !VmNames.IsValidGuest("Win ") &&
        !VmNames.IsValidGuest("Win.") && !VmNames.IsValidGuest("-Win"));
    Check("konuk adı aygıt adı ve tehlikeli karakter olamaz", !VmNames.IsValidGuest("CON") && !VmNames.IsValidGuest("nul.txt") &&
        !VmNames.IsValidGuest(@"a") && !VmNames.IsValidGuest("a/b") && !VmNames.IsValidGuest("a:b") && !VmNames.IsValidGuest(new string('a', 65)));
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

    string machine0 = Folder("rehber");
    File.WriteAllText(Path.Combine(machine0, "vm.toml"), "name = \"rehber\"\n");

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

    // --- Program içinden güncelleme ---
    byte[] newSetup = new byte[4096];
    newSetup[0] = 1;
    string newHash = Convert.ToHexString(SHA256.HashData(newSetup)).ToLowerInvariant();
    string Asset(string address) =>
        "{\"tag_name\":\"v1.0.0\",\"html_url\":\"https://github.com/EmirHanDinc/Pomona/releases/tag/v1.0.0\"," +
        "\"assets\":[{\"name\":\"Pomona-Setup-1.0.0.exe\",\"size\":4096,\"digest\":\"sha256:" + newHash +
        "\",\"browser_download_url\":\"" + address + "\"}]}";
    AppUpdate full = UpdateChecker.Parse(Asset(
        "https://github.com/EmirHanDinc/Pomona/releases/download/v1.0.0/Pomona-Setup-1.0.0.exe"), installedVersion)!;
    Check("kurulum dosyası bulunur", full.Setup != null && full.Sha256 == newHash && full.Size == 4096);
    Check("yabancı dosya indirilmez",
        UpdateChecker.Parse(Asset("https://example.invalid/Pomona-Setup-1.0.0.exe"), installedVersion)!.Setup == null);
    var server = new HttpClient(new Fixed(newSetup));
    string fetched = await AppUpdater.DownloadAsync(server, full, Folder("guncelleme"));
    Check("özeti tutan dosya indirilir", File.ReadAllBytes(fetched).SequenceEqual(newSetup));
    bool rejected = false;
    try { await AppUpdater.DownloadAsync(server, full with { Sha256 = new string('0', 64) }, Folder("bozuk")); }
    catch (InvalidDataException) { rejected = true; }
    Check("özeti tutmayan dosya silinir", rejected && !Directory.EnumerateFiles(Folder("bozuk")).Any());
    int installs = 0;
    var blocked = new UpdateViewModel(() => Task.FromResult<AppUpdate?>(full), null,
        (_, _) => { installs++; return Task.CompletedTask; }) { Blocked = () => "meşgul" };
    await blocked.CheckAsync();
    await blocked.UpdateAsync();
    Check("makine çalışırken güncellenmez", installs == 0);

    // Kurulum bitmeden program açılmaz; biri yazdığı sırayla bunu gösterir.
    string order = Path.Combine(Folder("yeniden ac"), "sira.txt");
    string fakeSetup = Path.Combine(Folder("yeniden ac"), "kur.cmd");
    string fakeProgram = Path.Combine(Folder("yeniden ac"), "ac.cmd");
    File.WriteAllText(fakeSetup, "@ping -n 3 127.0.0.1 >nul\r\n@echo kuruldu>>\"" + order + "\"\r\n@exit\r\n");
    File.WriteAllText(fakeProgram, "@echo acildi>>\"" + order + "\"\r\n@exit\r\n");
    using (var relaunch = System.Diagnostics.Process.Start(AppUpdater.Command(fakeSetup, fakeProgram))!)
        relaunch.WaitForExit(20000);
    for (int i = 0; i < 400; i++)
    {
        try
        {
            if (File.Exists(order) && File.ReadAllLines(order).Length >= 2)
                break;
        }
        catch (IOException) { }

        await Task.Delay(100);
    }
    Check("güncellemeden sonra program yeniden açılır" + " [" + string.Join("|", File.Exists(order) ? File.ReadAllLines(order) : new[] { "yok" }) + "]",
        File.ReadAllLines(order).SequenceEqual(new[] { "kuruldu", "acildi" }));
    int enableCode = 3010;
    bool hypervisorOn = false;
    var systemCheck = new SystemCheckViewModel(new SystemCheckOptions(
        () => new ComponentSet("t", fakeSetup, fakeSetup, Path.Combine(temp, "yok.exe"), "", false),
        () => hypervisorOn, () => true, () => Task.FromResult(enableCode), () => { }, () => { }, () => { }));
    Check("eksikler listelenir", systemCheck.HasMissing && systemCheck.MissingText.Contains("QEMU") &&
        systemCheck.MissingText.Contains("Hypervisor") && !systemCheck.MissingText.Contains("reims-ctl"));
    await systemCheck.EnableAsync();
    Check("açılan özellik yeniden başlatma ister",
        !systemCheck.Items[3].Ok && !systemCheck.Items[3].Action!.CanExecute(null) && systemCheck.Status.Length > 0);
    hypervisorOn = true;
    systemCheck.Refresh();
    Check("giderilen eksik uyarıdan düşer", !systemCheck.MissingText.Contains("Hypervisor"));

    Check("kurulum yalnızca gerekince açılır", !Pomona.App.NeedsSetup(false, true, true) &&
        Pomona.App.NeedsSetup(false, false, true) && Pomona.App.NeedsSetup(false, true, false));

    // --- macOS sürümü ve kurulum rehberi ---
    Check("sürüm dosya adından", MacVersions.FromInstaller(@"C:\x\macOS-Tahoe-26.7.3-25G342-offline-installer.img") == "macOS Tahoe 26.7.3");
    Check("sürümsüz indirme adı", MacVersions.FromInstaller("macOS-sequoia-online-installer.img") == "macOS Sequoia");
    Check("tanınmayan ad", MacVersions.FromInstaller("BaseSystem.img") == null);
    string versionFile = Path.Combine(temp, "surumler.txt");
    new MacVersions(versionFile).For("m1", "macOS-Sonoma-online-installer.img");
    Check("ilk öğrenilen sürüm korunur",
        new MacVersions(versionFile).For("m1", "macOS-Ventura-online-installer.img") == "macOS Sonoma" &&
        new MacVersions(versionFile).For("m1", "") == "macOS Sonoma");

    File.AppendAllText(Path.Combine(machine0, "vm.toml"), "[q35]\ninstaller = 'C:\\x\\macOS-Tahoe-26.7.3-offline-installer.img'\n");
    var withInstaller = new VirtualMachineViewModel(Pomona.Models.VirtualMachine.FromFolder(machine0));
    Check("imaj takılıyken rehber", withInstaller.HasInstaller && withInstaller.InstallGuide.Contains("install-macos.sh"));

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

    // --- Performans önerileri ---
    var slow = new Pomona.Models.VirtualMachine
        { Profile = "q35-x86_64", CPUs = 8, MemoryMiB = 16384, Graphics = "reims-vgpu", HasConfig = true };
    var hybrid = new PerfHost(new HostInfo(12, 31.7, 4, 100, PerformanceThreads: 8), 144, false);
    PerfFix[] Fixes() => PerformanceAdvisor.Assess(slow, hybrid).Select(t => t.Fix).ToArray();
    Check("hibrit işlemcide vCPU önerisi", HostAdvisor.SuggestCpus(hybrid.Resources) == 6);
    Check("takılan makine için öneriler",
        Fixes().SequenceEqual(new[] { PerfFix.UseNvme, PerfFix.DisplaySettings, PerfFix.Cpus, PerfFix.Memory }));
    slow.Settings["q35.disk_controller"] = "nvme";
    slow.CPUs = 6;
    slow.MemoryMiB = 12288;
    hybrid = hybrid with { RefreshHz = 120 };
    Check("ayarlanmış makinede yalnızca geri dönüş", Fixes().SequenceEqual(new[] { PerfFix.UseSata }));

    var gpus = GpuChoice.Parse(
        "By default a VM gets a discrete GPU.\n 1. NVIDIA GeForce RTX 4060 Laptop GPU  [10de:28a0]  C:\\a.json\n 2. Intel(R) UHD Graphics  [8086:46a3]  C:\\b.json\n");
    Check("ekran kartı listesi", gpus.Select(g => g.Value).SequenceEqual(new[] { "auto", "1", "2" }) &&
        gpus[2].Title == "Intel(R) UHD Graphics");
    Check("tek ekran kartında seçim yok", GpuChoice.Parse(" 1. Tek  [10de:1]  a.json").Count == 0);

    // --- Performans raporu ve otomatik iyileştirme ---
    GraphicsCounters? counters = GraphicsCounters.Parse(new[]
    {
        "reims-vgpu: degradation counts: rt-presents 5, vblank-dropped 1",
        "reims-vgpu: degradation counts: pipeline-create-replies 90, pipeline-create-replies-over-16ms 7, rt-presents 13509, vblank-dropped 102371\r",
        "reims-vgpu: rt-diag frames: 1"
    });
    Check("günlükteki son sayaçlar okunur", counters == new GraphicsCounters(13509, 102371, 7));

    // 6 saniyede bir ölçüm: 3 çekirdek kullanan makine, dolu işlemci, 1 GB boş bellek.
    PerfSample At(int second) => new(TimeSpan.FromSeconds(second), TimeSpan.FromSeconds(second * 3),
        1, second * 5, second * 100, false);

    string tuned = Folder("ayarlanacak");
    File.WriteAllText(Path.Combine(tuned, "vm.toml"),
        "name = \"ayarlanacak\"\nprofile = \"q35-x86_64\"\ncpus = 8\nmemory_mib = 16384\ndisk = \"disk.qcow2\"\n");
    var model = Pomona.Models.VirtualMachine.FromFolder(tuned);

    var session = new PerfSession(1, model, DateTime.Today);
    for (int second = 0; second <= 240; second += 6) session.Add(At(second));
    Check("kısa ölçümden rapor çıkmaz", session.Build(null) == null);
    for (int second = 246; second <= 600; second += 6) session.Add(At(second));
    PerfReport built = session.Build(counters)!;
    Check("oturum özeti", built.Minutes == 8 && Math.Abs(built.CoresUsed - 3) < 0.01 &&
        built.HostSaturatedShare == 1 && built.LowMemoryShare == 1 && built.BatteryShare == 0);

    var host12 = new Pomona.Services.HostInfo(12, 31.7, 4, 100, PerformanceThreads: 8);
    var proposed = PerformanceAnalyzer.Changes(built, model, host12);
    Check("rapora göre değişiklikler", proposed.Select(c => (c.Fix, c.To)).SequenceEqual(
        new[] { (PerfFix.Cpus, 6), (PerfFix.Memory, 12288), (PerfFix.UseNvme, 0) }));
    Check("boşta geçen ölçümde işlemciye dokunulmaz",
        PerformanceAnalyzer.Changes(built with { CoresPeak = 1.1 }, model, host12).All(c => c.Fix != PerfFix.Cpus));
    Check("sayacı olmayan günlükte grafik satırı yok",
        GraphicsCounters.Parse(new[] { "reims-vgpu: degradation counts: rt-pipeline-cache-bytes-most 8" }) == null);
    Check("ölçümden sonra ayar değiştiyse öneri yok",
        PerformanceAnalyzer.Changes(built with { Cpus = 4 }, model, host12).Count == 0);

    string reportsFile = Path.Combine(temp, "performance.json");
    var saved = new PerformanceStore(reportsFile);
    Check("ilk rapor bildirilir", saved.Add(tuned, built) && !saved.Add(tuned, built));
    saved.Add(tuned, built with { Started = DateTime.Today.AddHours(1) });
    PerfRecord reread = new PerformanceStore(reportsFile).For(tuned);
    Check("raporlar saklanır", reread.Previous == built && reread.Last!.Started == DateTime.Today.AddHours(1));

    // Uçtan uca: sahte reims-ctl ile çalışan makine kapanınca yalnızca güvenli ayarlar uygulanır.
    var fake = new FakeBackend(tuned);
    var reports = new PerformanceStore();
    reports.For(tuned).AutoApply = true;
    int clock = 0;
    var places = new ScanLocationStore(Path.Combine(temp, "konumlar.txt"), new[] { tuned });
    var main = new MainViewModel(places, new VmScanner(), fake, () => null, _ => { }, _ => true,
        new CreateOptions(temp, Array.Empty<string>(), _ => host12, () => null),
        new ManageOptions("", _ => null, false, () => new PerfHost(host12, 60, false), null, null,
            reports, _ => At(clock += 6)));
    await main.ScanAsync();
    Check("çalışan makine korunur", main.ProtectionReason != null);
    fake.Error = "ulaşılamadı";
    await main.RefreshStatesAsync();
    Check("durum okunamazsa koruma kalkmaz", main.ProtectionReason != null);
    fake.Error = null;
    for (int i = 0; i < 100; i++) await main.RefreshStatesAsync();
    Check("çalışırken ayar değişmez", fake.Commands.Count == 0);
    fake.State = Pomona.Models.VmState.Stopped;
    await main.RefreshStatesAsync();
    for (int i = 0; i < 100 && fake.Commands.Count == 0; i++) await Task.Delay(20);
    Check("kapanınca işlemci ve bellek uygulanır, disk değişmez",
        fake.Commands.SequenceEqual(new[] { "set ayarlanacak --cpus 6 --memory 12G" }));
    Check("geri alma bilgisi saklanır", reports.For(tuned).Undo == new PerfUndo(8, 16384, "ahci"));
    var closedNames = new List<string>();
    main.MachineStopped += closedNames.Add;
    fake.State = Pomona.Models.VmState.Running;
    await main.RefreshStatesAsync();
    fake.State = Pomona.Models.VmState.Stopped;
    await main.RefreshStatesAsync();
    await main.RefreshStatesAsync();
    Check("kapanan makine bir kez bildirilir", closedNames.Count == 1);
    await main.RefreshStatesAsync();
    Check("makine kapanınca koruma kalkar", main.ProtectionReason == null);

    // Disk bağlantısı değişmeden önce gerçek qemu-img ile anlık görüntü alınır.
    string qemuImg = ComponentLocator.CreateDefault().Find().QemuImg;

    // reims-ctl kurulu olmasa da elde bir qemu-img varsa disk testleri atlanmaz.
    string qemuFolder = Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\.local\share\reims-ctl\qemu");
    if (!File.Exists(qemuImg) && Directory.Exists(qemuFolder))
        qemuImg = Directory.GetFiles(qemuFolder, "qemu-img.exe", SearchOption.AllDirectories).FirstOrDefault() ?? qemuImg;

    if (File.Exists(qemuImg))
    {
        string disk = Path.Combine(tuned, "disk.qcow2");
        System.Diagnostics.Process.Start(qemuImg, new[] { "create", "-f", "qcow2", disk, "1M" }).WaitForExit();
        fake.State = Pomona.Models.VmState.Stopped;
        var main2 = new MainViewModel(places, new VmScanner(), fake, () => null, _ => { }, _ => true,
            new CreateOptions(temp, Array.Empty<string>(), _ => host12, () => null),
            new ManageOptions(qemuImg, _ => null, false, () => new PerfHost(host12, 60, false), null, null,
                new PerformanceStore(), null));
        await main2.ScanAsync();
        fake.Commands.Clear();
        PerfChange nvme = new(PerfFix.UseNvme, 0, 0, "");
        await main2.Manage.OptimizeAsync(main2.Machines[0], new[] { nvme }, ask: false);
        var taken = await new SnapshotTool(qemuImg).ListAsync(disk);
        Check("NVMe'ye geçmeden önce anlık görüntü alınır",
            taken.Count == 1 && taken[0].Name.StartsWith("pomona-oncesi-") &&
            fake.Commands.SequenceEqual(new[] { "set ayarlanacak --disk-controller nvme" }));
    }

    Check("az disk uyarısı yalnızca eşiğin altında",
        HostResources.DiskIsLow(9.9) && !HostResources.DiskIsLow(10) && !HostResources.DiskIsLow(null));
    Check("makine klasörünün diski okunur", HostResources.FreeDisk(temp) > 0);

    // --- Disk denetimi ---
    Check("denetim sonucu okunur",
        DiskCheck.Parse(3, "{\"leaks\": 4}") == new DiskCheck(0, 4) &&
        DiskCheck.Parse(2, "{}") == new DiskCheck(1, 0));

    if (File.Exists(qemuImg))
    {
        var tool = new SnapshotTool(qemuImg);
        string checkedDisk = Path.Combine(temp, "denetim.qcow2");
        System.Diagnostics.Process.Start(qemuImg, new[] { "create", "-f", "qcow2", "-o", "preallocation=metadata", checkedDisk, "4M" }).WaitForExit();
        Check("sağlam diskte hata yok", await tool.CheckAsync(checkedDisk) == new DiskCheck(0, 0));

        // Referans sayaçları silinir: dolu kümeler boş görünür.
        using (var stream = File.OpenWrite(checkedDisk))
        {
            stream.Position = 0x20000;
            stream.Write(new byte[0x10000]);
        }

        byte[] damaged = File.ReadAllBytes(checkedDisk);
        Check("bozuk disk bildirilir", (await tool.CheckAsync(checkedDisk)).Corruptions > 0);
        Check("denetim diski değiştirmez", File.ReadAllBytes(checkedDisk).AsSpan().SequenceEqual(damaged));
    }

    // --- Diski büyütme (yalnızca geçici klasördeki deneme diski) ---
    if (File.Exists(qemuImg))
    {
        var grower = new SnapshotTool(qemuImg);
        string small = Path.Combine(temp, "buyut.qcow2");
        System.Diagnostics.Process.Start(qemuImg, new[] { "create", "-f", "qcow2", small, "1G" }).WaitForExit();
        await grower.GrowAsync(small, 2);
        Check("disk büyür", await grower.VirtualSizeAsync(small) == 2L << 30);
        bool shrunk = true;
        try { await grower.GrowAsync(small, 1); }
        catch (IOException) { shrunk = false; }
        Check("disk küçültülmez", !shrunk && await grower.VirtualSizeAsync(small) == 2L << 30);
    }

    // --- İndirilen imajlar ---
    string images = Folder("imajlar");
    string attached = Path.Combine(images, "takili.img");
    string spare = Path.Combine(images, "bos.dmg.part");
    File.WriteAllBytes(attached, new byte[10]);
    File.WriteAllBytes(spare, new byte[10]);
    File.WriteAllText(Path.Combine(images, ".lock"), "");
    string owner = Folder("imaj sahibi");
    File.WriteAllText(Path.Combine(owner, "vm.toml"), "name = \"sahip\"\n[q35]\ninstaller = '" + attached + "'\n");
    var owners = new[] { new VirtualMachineViewModel(Pomona.Models.VirtualMachine.FromFolder(owner)) };
    var warnings = new List<string>();
    bool creating = false;
    var downloads = new DownloadsViewModel(new[] { images }, () => owners, () => creating, _ => true,
        warnings.Add, new AppLog());
    downloads.Refresh();
    Check("imajlar ve yarım indirmeler listelenir", downloads.Items.Count == 2);
    downloads.Delete(attached);
    Check("takılı imaj silinmez", File.Exists(attached) && warnings.Count == 1);
    creating = true;
    downloads.Delete(spare);
    Check("oluşturma sürerken silinmez", File.Exists(spare));
    creating = false;
    downloads.Delete(spare);
    Check("onaylanan imaj silinir", !File.Exists(spare) && downloads.Items.Count == 1);

    // --- Tek kopya ---
    string instanceName = "Pomona.Test." + Guid.NewGuid().ToString("N");
    var asked = new ManualResetEventSlim();
    using (SingleInstance first = SingleInstance.TryAcquire(instanceName, TimeSpan.Zero)!)
    {
        first.OnShowRequested(asked.Set);
        SingleInstance? second = null;
        var other = new Thread(() => second = SingleInstance.TryAcquire(instanceName, TimeSpan.Zero));
        other.Start();
        other.Join();
        Check("ikinci kopya açılmaz, ilkine haber verir", second == null && asked.Wait(5000));
    }

    // --- WSM güncellemesi "current" bağlantısını kaldırırsa ---
    string profile = Folder("profil");
    string versionedBin = Directory.CreateDirectory(
        Path.Combine(profile, ".local", "share", "reims-ctl", "qemu", "20261207-x", "bin")).FullName;
    string cargo = Directory.CreateDirectory(Path.Combine(profile, ".cargo", "bin")).FullName;
    foreach (string program in new[] { Path.Combine(versionedBin, "qemu-system-x86_64.exe"),
                 Path.Combine(cargo, "reims-ctl.exe"), Path.Combine(cargo, "reims-util.exe") })
        File.WriteAllText(program, "");
    ComponentSet found = new ComponentLocator(Folder("yerel"), profile).Find();
    Check("sürüm klasöründeki QEMU bulunur", found.IsComplete && found.Managed &&
        found.QemuSystem.StartsWith(versionedBin, StringComparison.OrdinalIgnoreCase));

    // --- Ekran sayısı ve SSH portu ---
    var plain = new VmSettings(4, 8192, "reims-vgpu", "1920x1080", true, true);
    Check("ekran ve SSH yalnızca değişince gönderilir",
        ManageCommands.Set("m", plain, plain) == null &&
        ManageCommands.Set("m", plain, plain with { Displays = 2, SshPort = 2222 })!
            .SequenceEqual(new[] { "set", "m", "--displays", "2", "--ssh-port", "2222" }));

    Check("kenarlıksız ve kapatma süresi gönderilir",
        ManageCommands.Set("m", plain, plain with { Borderless = true, StopTimeout = 0 })!
            .SequenceEqual(new[] { "set", "m", "--borderless", "true", "--stop-timeout", "0" }) &&
        ManageCommands.UpdateOpenCore("m").SequenceEqual(new[] { "update-opencore", "m" }));

    // --- Duraklat, devam et, otomatik yedek (sahte reims-ctl ve sahte QMP) ---
    string pausable = Folder("duraklar");
    File.WriteAllText(Path.Combine(pausable, "vm.toml"), "name = \"ayarlanacak\"\ndisk = \"disk.qcow2\"\n");
    File.WriteAllBytes(Path.Combine(pausable, "disk.qcow2"), new byte[] { 1, 2, 3 });
    var pauseBackend = new FakeBackend(pausable) { State = Pomona.Models.VmState.Running };
    bool frozen = false;
    var pauser = new MainViewModel(
        new ScanLocationStore(Path.Combine(temp, "duraklat.txt"), new[] { pausable }), new VmScanner(),
        pauseBackend, () => null, _ => { }, _ => true,
        new CreateOptions(temp, Array.Empty<string>(), _ => host12, () => null))
    {
        Qmp = (_, command, _) =>
        {
            if (command == "stop") frozen = true;
            return Task.FromResult<string?>(command == "query-status"
                ? "{\"status\": \"" + (frozen ? "paused" : "running") + "\"}" : "{}");
        }
    };
    await pauser.ScanAsync();
    var paused = pauser.Machines[0];
    pauser.PauseCommand.Execute(paused);
    for (int i = 0; i < 100 && (!paused.IsPaused || paused.IsBusy); i++) await Task.Delay(20);
    Check("duraklatılan makine kapatılamaz, devam ettirilebilir",
        paused.IsPaused && !paused.CanStop && paused.CanResume && paused.CanForceStop);
    pauser.ResumeCommand.Execute(paused);
    frozen = false;
    for (int i = 0; i < 100 && (paused.IsPaused || paused.IsBusy); i++) await Task.Delay(20);
    await pauser.RefreshStatesAsync();
    Check("devam reims-ctl resume ile yapılır",
        pauseBackend.Commands.Contains("resume ayarlanacak") && !paused.IsPaused && paused.CanStop);

    string backups = Folder("otomatik yedekler");
    await pauser.AutoBackupAsync(7, backups, DateTime.Now);
    Check("çalışan makine otomatik yedeklenmez", Directory.GetDirectories(backups).Length == 0);
    pauseBackend.State = Pomona.Models.VmState.Stopped;
    await pauser.RefreshStatesAsync();
    await pauser.AutoBackupAsync(0, backups, DateTime.Now);
    Check("kapalıyken yedek alınmaz", Directory.GetDirectories(backups).Length == 0);
    await pauser.AutoBackupAsync(7, backups, DateTime.Now);
    Check("durmuş makine yedeklenir", Directory.GetDirectories(backups).Length == 1);
    await pauser.AutoBackupAsync(7, backups, DateTime.Now.AddDays(1));
    Check("süresi gelmeden yeniden yedeklenmez", Directory.GetDirectories(backups).Length == 1);

    // --- Kısayol ---
    string link = DesktopShortcut.Create(Folder("masaustu"), "mac:1", Folder("kisayol makinesi"),
        Environment.ProcessPath!);
    Check("kısayol oluşur", File.Exists(link) && link.EndsWith("mac_1 (Pomona).lnk"));
    Check("kısayol isteği okunur", DesktopShortcut.Requested(new[] { "--start", @"C:\x y" }) == @"C:\x y" &&
        DesktopShortcut.Requested(new[] { "--start" }) == null && DesktopShortcut.Requested(new[] { "--setup" }) == null);

    string requestName = "Pomona.Test." + Guid.NewGuid().ToString("N");
    using (SingleInstance owner2 = SingleInstance.TryAcquire(requestName, TimeSpan.Zero)!)
    {
        var sender = new Thread(() => SingleInstance.TryAcquire(requestName, TimeSpan.Zero, @"C:\makine"));
        sender.Start();
        sender.Join();
        Check("ikinci kopyanın isteği bir kez okunur",
            owner2.TakeRequest() == @"C:\makine" && owner2.TakeRequest() == null);
    }

    // --- QMP: diski olmayan, başlamadan bekleyen gerçek bir QEMU ---
    string qemuSystem = Path.Combine(Path.GetDirectoryName(qemuImg) ?? "", "qemu-system-x86_64.exe");
    if (File.Exists(qemuSystem))
    {
        string qmpFolder = Folder("q");
        using var qemu = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(qemuSystem,
            $"-nodefaults -display none -machine q35 -S -qmp \"unix:{Path.Combine(qmpFolder, "qmp.sock")},server=on,wait=off\"")
            { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            string? state = null;
            for (int i = 0; i < 100 && state == null; i++)
            {
                await Task.Delay(100);
                state = await QmpClient.ExecuteAsync(qmpFolder, "query-status");
            }
            string? continued = await QmpClient.ExecuteAsync(qmpFolder, "cont");
            string? afterCont = await QmpClient.ExecuteAsync(qmpFolder, "query-status");
            string? stopped = await QmpClient.ExecuteAsync(qmpFolder, "stop");
            string? after = await QmpClient.ExecuteAsync(qmpFolder, "query-status");
            // Soket makine klasöründe değilse QEMU'nun komut satırından bulunur.
            Check("soket yolu süreçten okunur",
                (await QmpClient.ExecuteAsync(Folder("baska"), "query-status", qemu.Id))?.Contains("paused") == true);
            Check("QMP ile duraklatılır", state != null && continued != null && stopped != null &&
                afterCont!.Contains("\"running\"") && after!.Contains("\"paused\""));
        }
        finally
        {
            qemu.Kill();
        }
    }
    Check("soketi olmayan makinede QMP yanıt vermez", await QmpClient.ExecuteAsync(Folder("soketsiz"), "stop") == null);

    // --- Linux ve Windows makineleri ---
    var winGuest = new GuestConfig { Name = "pencere", Os = GuestOs.Windows, Cpus = 2, MemoryMiB = 2048, Iso = @"C:\iso\w,11.iso" };
    var winArgs = GuestCommand.Arguments(winGuest, @"C:\m\pencere", @"C:\q\share");
    var linArgs = GuestCommand.Arguments(
        new GuestConfig { Name = "pengu", Os = GuestOs.Linux, Network = false }, @"C:\m\pengu", @"C:\q\share");
    Check("Windows NVMe, e1000e ve VGA kullanır; ISO'nun virgülü ikilenir",
        winArgs.Contains("nvme,drive=disk0,serial=pomona0,bootindex=2") &&
        winArgs.Contains("e1000e,netdev=net0") && winArgs.Contains("VGA,vgamem_mb=64") &&
        winArgs.Contains(@"if=none,id=cd0,media=cdrom,readonly=on,file=C:\iso\w,,11.iso") &&
        winArgs.Contains("base=localtime"));
    Check("Linux virtio kullanır; ağ kapalıyken kart yok, ISO yoksa CD yok",
        linArgs.Contains("virtio-blk-pci,drive=disk0,bootindex=2") && linArgs.Contains("VGA,vgamem_mb=64") &&
        linArgs.Contains("none") && !linArgs.Any(a => a.StartsWith("virtio-net")) &&
        !linArgs.Any(a => a.Contains("cd0")));
    Check("konuk ayarı sürüm farkını taşır",
        GuestRunner.Apply(winGuest, new[] { "--cpus", "4", "--memory", "6G", "--network", "false" }, out _) &&
        winGuest is { Cpus: 4, MemoryMiB: 6144, Network: false } &&
        !GuestRunner.Apply(winGuest, new[] { "--displays", "2" }, out string? unknown) && unknown != null);

    byte[] store = GuestCommand.NewVarsStore();
    Check("değişken deposu edk2 başlığını taşır",
        store.Length == GuestCommand.VarsBytes && System.Text.Encoding.ASCII.GetString(store, 0x28, 4) == "_FVH" &&
        store[^1] == 0xFF);

    string guestRoot = Folder("konuklar");
    GuestStore.Root = guestRoot;
    string qemuBin = Path.GetDirectoryName(qemuImg) ?? "";
    var runner = new GuestRunner(Path.Combine(qemuBin, "qemu-system-x86_64.exe"), qemuImg) { Display = "none" };
    var gl = new GuestConfig { Name = "deneme linux 1", Os = GuestOs.Linux, Cpus = 1, MemoryMiB = 512, DiskGiB = 1 };
    string glFolder = GuestStore.FolderOf(gl.Name);

    Check("konuk makine dosyaları yapılır", (await runner.CreateFilesAsync(gl, default)).Success &&
        File.Exists(GuestCommand.DiskFile(glFolder)) &&
        new FileInfo(GuestCommand.VarsFile(glFolder)).Length == GuestCommand.VarsBytes);
    var guestModel = Pomona.Models.VirtualMachine.FromFolder(glFolder);
    Check("konuk klasörü makine olarak taranır",
        new VmScanner().Scan(new[] { guestRoot }).Machines.Count == 1 &&
        guestModel is { Guest: GuestOs.Linux, CPUs: 1, MemoryMiB: 512 } && guestModel.DiskFileBytes > 0);
    Check("konuk adı Pomona klasöründe aranır", runner.Has(gl.Name) && !runner.Has("yok") && !runner.Has(@"..\x"));
    Check("kapalı konuk durdu görünür", runner.States().Values.Single().State == Pomona.Models.VmState.Stopped);

    if (File.Exists(runner.Display == "none" ? Path.Combine(qemuBin, "qemu-system-x86_64.exe") : ""))
    {
        CommandResult started = await runner.RunAsync(VmAction.Start, gl.Name, default);
        Check("konuk gerçek QEMU ile başlar" + (started.Error ?? ""), started.Success);
        var guestRun = runner.States().Values.Single();
        Check("başlayan konuk çalışıyor görünür", guestRun is { State: Pomona.Models.VmState.Running, Pid: not null });
        string? status = await QmpClient.ExecuteAsync(glFolder, "query-status", guestRun.Pid);
        Check("konuk QMP'ye yanıt verir", status != null && status.Contains("running"));
        Check("konukta duraklat ve devam", await QmpClient.ExecuteAsync(glFolder, "stop", guestRun.Pid) != null &&
            (await runner.ManageAsync(new[] { "resume", gl.Name })).Success &&
            (await QmpClient.ExecuteAsync(glFolder, "query-status", guestRun.Pid))!.Contains("running"));
        Check("çalışan konuk silinmez ve ayarı değişmez",
            !(await runner.ManageAsync(new[] { "delete", gl.Name, "-y" })).Success &&
            !(await runner.ManageAsync(new[] { "set", gl.Name, "--cpus", "2" })).Success &&
            Directory.Exists(glFolder));
        Check("konuk zorla kapatılır", (await runner.RunAsync(VmAction.ForceStop, gl.Name, default)).Success &&
            runner.States().Values.Single().State == Pomona.Models.VmState.Stopped);

        // QEMU sert sonlandırılırsa (çökme, görev yöneticisi) soket dosyası kalır; yeniden başlatma ve silme yine çalışmalı.
        Check("konuk yeniden başlar", (await runner.RunAsync(VmAction.Start, gl.Name, default)).Success);
        int? hardPid = runner.States().Values.Single().Pid;
        string? hardSocket = GuestCommand.LiveSocket(glFolder);
        Check("soket makine klasöründe değil", hardSocket != null && !hardSocket.StartsWith(glFolder, StringComparison.OrdinalIgnoreCase));
        System.Diagnostics.Process.GetProcessById(hardPid!.Value).Kill();
        await Task.Delay(1500);
        Check("sert sonlanan konuk kapalı görünür", runner.States().Values.Single().State == Pomona.Models.VmState.Stopped);
        Check("sert sonlandıktan sonra konuk yeniden başlar", (await runner.RunAsync(VmAction.Start, gl.Name, default)).Success &&
            runner.States().Values.Single().State == Pomona.Models.VmState.Running);
        Check("konuk yine zorla kapatılır", (await runner.RunAsync(VmAction.ForceStop, gl.Name, default)).Success);
    }

    // ISO bulma ve indirme.
    {
        string sums =
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa *ubuntu-24.04.3-desktop-amd64.iso\n" +
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb *ubuntu-24.04.10-desktop-amd64.iso\n" +
            "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc *ubuntu-24.04.5.1-desktop-amd64.iso\n" +
            "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd *ubuntu-24.04.5-live-server-amd64.iso\n";
        var listed = IsoCatalog.ParseChecksums(sums, new Regex(@"^ubuntu-[\d.]+-desktop-amd64\.iso$"));
        Check("ISO listesinde en yeni sürüm başta", listed.Count == 3 && listed[0].File == "ubuntu-24.04.10-desktop-amd64.iso");
        Check("ISO listesinde başka çeşit dosya alınmaz", listed.All(f => !f.File.Contains("live-server")));

        string yaml = "-\n  title: \"Xen\"\n  flavor: alpine-xen\n  iso: alpine-xen-3.25.0-x86_64.iso\n  sha256: " + new string('1', 64) +
            "\n-\n  flavor: alpine-virt\n  file: alpine-virt-3.25.0-x86_64.iso\n  iso: alpine-virt-3.25.0-x86_64.iso\n  size: 71303168\n  sha256: " +
            new string('a', 64) + "\n  sha512: ff\n-\n  flavor: alpine-extended\n  iso: x.iso\n  sha256: " + new string('2', 64) + "\n";
        var alpineEntry = IsoCatalog.ParseAlpine(yaml);
        Check("Alpine kaydı doğru okunur", alpineEntry is { File: "alpine-virt-3.25.0-x86_64.iso", Size: 71303168 } e && e.Hash == new string('a', 64));
        Check("Alpine kaydı yoksa boş döner", IsoCatalog.ParseAlpine("- flavor: alpine-xen\n  iso: a.iso\n") == null);

        byte[] data = RandomNumberGenerator.GetBytes(300_000);
        string goodHash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        int served = 0;
        using var listener = new HttpListener();
        int port = 0;

        for (int tries = 0; tries < 20 && !listener.IsListening; tries++)
        {
            port = Random.Shared.Next(20000, 40000);
            listener.Prefixes.Clear();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");

            try { listener.Start(); } catch (HttpListenerException) { }
        }

        var serving = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;

                try { context = await listener.GetContextAsync(); }
                catch (Exception) { return; }

                served++;
                context.Response.ContentLength64 = data.Length;
                await context.Response.OutputStream.WriteAsync(data);
                context.Response.Close();
            }
        });

        string isoDir = Path.Combine(Path.GetTempPath(), "pomona-iso-" + Guid.NewGuid().ToString("N"));
        using var isoHttp = new HttpClient();
        var okOffer = new IsoOffer("deneme", GuestOs.Linux, $"http://127.0.0.1:{port}/a.iso", "a.iso", goodHash, data.Length, null);
        var lastPercent = 0;
        string downloaded = await IsoDownloader.DownloadAsync(isoHttp, okOffer, isoDir, new Progress<int>(p => lastPercent = p));
        await Task.Delay(100);
        Check("ISO indirilir ve özeti doğrulanır", File.Exists(downloaded) && File.ReadAllBytes(downloaded).SequenceEqual(data) && lastPercent == 100);
        Check("ISO yarım dosya bırakmaz", !File.Exists(downloaded + ".part"));

        int before = served;
        await IsoDownloader.DownloadAsync(isoHttp, okOffer, isoDir);
        Check("doğrulanan ISO yeniden indirilmez", served == before);

        var badOffer = okOffer with { FileName = "b.iso", Sha256 = new string('0', 64) };
        bool hashRejected = false;

        try { await IsoDownloader.DownloadAsync(isoHttp, badOffer, isoDir); }
        catch (InvalidDataException) { hashRejected = true; }

        Check("özeti uyuşmayan ISO reddedilir ve silinir",
            hashRejected && !File.Exists(Path.Combine(isoDir, "b.iso")) && !File.Exists(Path.Combine(isoDir, "b.iso.part")));

        var sizeOnly = okOffer with { FileName = "c.iso", Sha256 = null, Size = data.Length };
        Check("özeti olmayan ISO boyutla doğrulanır", File.Exists(await IsoDownloader.DownloadAsync(isoHttp, sizeOnly, isoDir)));

        bool wrongSize = false;

        try { await IsoDownloader.DownloadAsync(isoHttp, sizeOnly with { FileName = "d.iso", Size = data.Length + 5 }, isoDir); }
        catch (InvalidDataException) { wrongSize = true; }

        Check("boyutu uyuşmayan ISO reddedilir", wrongSize && !File.Exists(Path.Combine(isoDir, "d.iso")));

        bool badName = false;

        try { await IsoDownloader.DownloadAsync(isoHttp, okOffer with { FileName = @"..\evil.iso" }, isoDir); }
        catch (InvalidDataException) { badName = true; }

        Check("tehlikeli dosya adı reddedilir", badName && !File.Exists(Path.Combine(Path.GetDirectoryName(isoDir)!, "evil.iso")));

        listener.Stop();
        await serving;
        Directory.Delete(isoDir, true);

        // Gerçek kaynaklar: ağ yoksa atlanır.
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };

            foreach (IsoSource source in IsoCatalog.All.Where(s => !s.IsManual))
            {
                IsoOffer offer = await source.Resolve(web, CancellationToken.None);
                Check("kaynak çözülür: " + source.Title,
                    offer.FileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) && offer.Size > 50_000_000 &&
                    offer.Url.StartsWith("https://") && (offer.Os == GuestOs.Windows) == (offer.Sha256 == null));
            }
        }
        catch (HttpRequestException)
        {
            Console.WriteLine("ağ yok: gerçek ISO kaynakları denenmedi");
        }
        catch (TaskCanceledException)
        {
            Console.WriteLine("ağ yok: gerçek ISO kaynakları denenmedi");
        }
    }

    // İsteğe bağlı gerçek önyükleme: POMONA_GUEST_ISO ve POMONA_GUEST_SHOT ortam değişkenleri verilirse.
    string? bootIso = Environment.GetEnvironmentVariable("POMONA_GUEST_ISO");
    // POMONA_GUEST_DL=1: ISO'yu uygulamanın indiricisiyle gerçekten indirir (Alpine, küçük).
    if (Environment.GetEnvironmentVariable("POMONA_GUEST_DL") == "win10")
    {
        using var real = new HttpClient();
        IsoOffer offer10 = await IsoCatalog.For(GuestOs.Windows).Single(s => s.Title.StartsWith("Windows 10")).Resolve(real, default);
        Console.WriteLine("win10: " + offer10.FileName + " " + offer10.Size);
        int last10 = -1;
        string path10 = await IsoDownloader.DownloadAsync(real, offer10, IsoDownloader.DefaultFolder,
            new Progress<int>(p => { if (p / 5 != last10) { last10 = p / 5; Console.WriteLine("win10 %" + p); } }));
        Console.WriteLine("win10 hazir: " + path10 + " " + await IsoDownloader.VerifyAsync(path10, offer10));
        Environment.Exit(0);
    }
    if (Environment.GetEnvironmentVariable("POMONA_GUEST_DL") == "1")
    {
        using var real = new HttpClient();
        IsoOffer alpineOffer = await IsoCatalog.For(GuestOs.Linux).Single(s => s.Title.StartsWith("Alpine")).Resolve(real, default);
        string dlDir = Path.Combine(Path.GetTempPath(), "pomona-dl-" + Guid.NewGuid().ToString("N"));
        int seen = 0;
        bootIso = await IsoDownloader.DownloadAsync(real, alpineOffer, dlDir, new Progress<int>(p => seen = p));
        Check("gerçek ISO indirildi ve özeti doğrulandı: " + alpineOffer.FileName, File.Exists(bootIso) && seen == 100 && await IsoDownloader.VerifyAsync(bootIso, alpineOffer));
    }
    if (bootIso != null && File.Exists(bootIso))
    {
        var boot = new GuestConfig { Name = "onyukleme", Os = GuestOs.Linux, Cpus = 2, MemoryMiB = 1024, DiskGiB = 2, Iso = bootIso };
        await runner.CreateFilesAsync(boot, default);
        CommandResult up = await runner.RunAsync(VmAction.Start, boot.Name, default);
        string bootFolder = GuestStore.FolderOf(boot.Name);
        await Task.Delay(45000);
        string? shot = await QmpClient.ExecuteAsync(bootFolder, "query-status", GuestRunner.RunningPid(bootFolder, out _));
        Console.WriteLine("onyukleme: " + up.Success + " " + shot);
        string ppm = Environment.GetEnvironmentVariable("POMONA_GUEST_SHOT") ?? "";
        if (ppm.Length > 0)
        {
            // screendump için dosya adı gerekir; QmpClient yalnızca argümansız komut gönderdiğinden doğrudan soket.
            using var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
            await sock.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(GuestCommand.LiveSocket(bootFolder)!));
            using var ns = new System.Net.Sockets.NetworkStream(sock);
            using var rd = new StreamReader(ns); using var wr = new StreamWriter(ns) { AutoFlush = true };
            await rd.ReadLineAsync();
            await wr.WriteAsync("{\"execute\":\"qmp_capabilities\"}\n"); await rd.ReadLineAsync();
            await wr.WriteAsync("{\"execute\":\"screendump\",\"arguments\":{\"filename\":\"" + ppm.Replace("\\", "/") + "\"}}\n");
            Console.WriteLine("onyukleme ekran: " + await rd.ReadLineAsync());
        }
        await runner.RunAsync(VmAction.ForceStop, boot.Name, default);
        await runner.ManageAsync(new[] { "delete", boot.Name, "-y" });
    }

    Check("kapalı konuğun ayarı değişir ve ISO takılır",
        (await runner.ManageAsync(new[] { "set", gl.Name, "--cpus", "2", "--memory", "1G" })).Success &&
        GuestStore.Read(glFolder) is { Cpus: 2, MemoryMiB: 1024 } &&
        !(await runner.ManageAsync(new[] { "insert", gl.Name, @"C:\yok.iso" })).Success);
    Check("konuk listeden çıkarılamaz, dosyalarıyla silinir",
        !(await runner.ManageAsync(new[] { "delete", gl.Name, "--keep-files", "-y" })).Success && Directory.Exists(glFolder) &&
        (await runner.ManageAsync(new[] { "delete", gl.Name, "-y" })).Success && !Directory.Exists(glFolder));

    // --- Makineler arası ağ ---
    string qemuSystem0 = Path.Combine(Path.GetDirectoryName(qemuImg) ?? "", "qemu-system-x86_64.exe");
    string lanFolder = Folder("aglar");
    File.WriteAllText(Path.Combine(lanFolder, "vm.toml"),
        "name = \"aglar\"\nextra_args = [\n    \"-device\",\n    'usb-mouse',\n]\n\n[network]\nmac = \"52:54:00:aa:bb:cc\"\n");
    var lanModel = Pomona.Models.VirtualMachine.FromFolder(lanFolder);
    var withLan = MachineLan.Arguments(lanModel.ExtraArgs, "52:54:00:aa:bb:cc", true);
    Check("ağ eklenince kullanıcının ek argümanı korunur",
        lanModel.ExtraArgs.SequenceEqual(new[] { "-device", "usb-mouse" }) &&
        lanModel.Settings["network.mac"] == "52:54:00:aa:bb:cc" && !MachineLan.Enabled(lanModel) &&
        withLan.Count == 6 && withLan[5].EndsWith("mac=52:55:00:aa:bb:cc"));
    Check("ağ kapatılınca yalnızca Pomona'nın argümanları çıkar",
        MachineLan.Arguments(withLan, "", false).SequenceEqual(lanModel.ExtraArgs));
    Check("ek argümanlar tırnaklanır",
        MachineLan.Quote(new[] { "-a", "x y", "o'k" }) == @"-a 'x y' 'o'\''k'" && MachineLan.Quote(Array.Empty<string>()) == "");
    var lanOff = new VmSettings(1, 1, "g", "r", true, true);
    Check("ağ değişince extra-args gönderilir",
        ManageCommands.Set("m", lanOff, lanOff with { Lan = true }, "-x")!.Last() == "--extra-args=-x");

    // İki gerçek QEMU: biri ağdan açılmayı dener, diğeri yayınını alır.
    using (LanHub hub = LanHub.TryStart(0)!)
    {
        if (File.Exists(qemuSystem0))
        {
            string capture = Path.Combine(Folder("lan"), "alan.pcap");
            System.Diagnostics.Process Start(string mac, string more) => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(qemuSystem0,
                    "-nodefaults -display none -m 256 -netdev " +
                    MachineLan.Arguments(Array.Empty<string>(), mac, true, hub.Port)[1] +
                    " -device virtio-net-pci,netdev=pomonalan,mac=" + mac + " " + more)
                { CreateNoWindow = true, UseShellExecute = false })!;

            using var receiver = Start("52:55:00:00:00:02",
                $"-object filter-dump,id=f,netdev=pomonalan,file=\"{capture}\"");
            for (int i = 0; i < 100 && hub.Count < 1; i++) await Task.Delay(100);
            using var sender = Start("52:55:00:00:00:01", "-boot n");

            byte[] from = { 0x52, 0x55, 0, 0, 0, 1 };
            bool arrived = false;
            for (int i = 0; i < 200 && !arrived; i++)
            {
                await Task.Delay(100);
                if (!File.Exists(capture)) continue;
                using var captured = new FileStream(capture, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var bytes = new MemoryStream();
                captured.CopyTo(bytes);
                arrived = bytes.ToArray().AsSpan().IndexOf(from) >= 0;
            }
            sender.Kill();
            receiver.Kill();
            Check("bir makinenin yayını diğerine ulaşır", arrived);
        }
    }

    // --- Yedek doğrulama ---
    string original = Folder("asil");
    File.WriteAllText(Path.Combine(original, "vm.toml"), "name = \"asil\"\ndisk = \"disk.qcow2\"\n");
    File.WriteAllBytes(Path.Combine(original, "disk.qcow2"), new byte[] { 1, 2, 3, 4 });
    var silent = new Progress<string>(_ => { });
    string copy = await VmBackup.CopyAsync(
        Pomona.Models.VirtualMachine.FromFolder(original), Path.Combine(temp, "yedekler"), silent, default);
    Check("sağlam yedek doğrulanır", await VmBackup.VerifyAsync(copy, silent, default) is { Count: 0 });
    File.WriteAllBytes(Path.Combine(copy, "disk.qcow2"), new byte[] { 1, 2, 3, 5 });
    File.Delete(Path.Combine(copy, "vm.toml"));
    Check("değişen ve silinen dosya bildirilir",
        (await VmBackup.VerifyAsync(copy, silent, default))!.Order().SequenceEqual(new[] { "disk.qcow2", "vm.toml" }));
    Check("listesiz klasör denetlenmez", await VmBackup.VerifyAsync(original, silent, default) == null);

    // --- Yedek hatırlatması ---
    var now = new DateTime(2026, 6, 1);
    Check("yedeği olmayan makine hatırlatılır", BackupHistory.Reminder(null, now) != null);
    Check("yeni yedekte hatırlatma yok", BackupHistory.Reminder(now.AddDays(-29), now) == null);
    Check("30 günlük yedek hatırlatılır", BackupHistory.Reminder(now.AddDays(-30), now)!.Contains("30"));
    string historyFile = Path.Combine(temp, "backups.txt");
    new BackupHistory(historyFile).Remember(original, now);
    Check("yedek tarihi saklanır", new BackupHistory(historyFile).For(original.ToUpperInvariant()) == now);
    new BackupHistory(historyFile).Forget(original);
    Check("unutulan tarih silinir", new BackupHistory(historyFile).For(original) == null);

    // --- Makine penceresi: denetim çubuğu üste sığar ---
    var work = new ScreenRect(0, 0, 1920, 1032);
    Check("büyük pencere çubuğa yer açacak kadar küçülür",
        EmulatorWindow.Fit(new ScreenRect(-8, 0, 1920, 1080), work, 46) == new ScreenRect(0, 46, 1920, 986));
    Check("sığan pencere yerinde kalır",
        EmulatorWindow.Fit(new ScreenRect(100, 100, 800, 600), work, 46) == new ScreenRect(100, 100, 800, 600));

    var screen = new ScreenRect(0, 0, 1920, 1080);
    var floating = new ScreenRect(740, 0, 440, 36);
    Check("imleç üst ortaya gelince çubuk çıkar", EmulatorWindow.Reveal(false, 960, 0, screen, floating));
    Check("üst köşede (macOS menüsü) çubuk çıkmaz", !EmulatorWindow.Reveal(false, 40, 0, screen, floating));
    Check("üstün biraz altında çubuk çıkmaz", !EmulatorWindow.Reveal(false, 960, 12, screen, floating));
    Check("üzerindeyken kalır, uzaklaşınca gizlenir",
        EmulatorWindow.Reveal(true, 960, 40, screen, floating) && !EmulatorWindow.Reveal(true, 960, 200, screen, floating));

    // --- Koruma: Windows'a istek yalnızca durum değişince gider ---
    var guard = new FakeGuard();
    var protection = new RunProtection(guard);
    protection.Set(null);
    protection.Set("a");
    protection.Set("a");
    protection.Set("b");
    protection.Set(null);
    Check("kapanış ve uyku istekleri doğru sırada",
        guard.Calls.SequenceEqual(new[] { "beklet a", "uyanık True", "beklet b", "bırak", "uyanık False" }));

    // --- Dil: arayüzdeki her metnin İngilizcesi olmalı ve yer tutucuları aynı kalmalı ---
    string sources = Path.GetFullPath(Path.Combine(SourceFolder(), "..", "..", "Pomona"));
    var keys = new HashSet<string>();
    var unwrapped = new List<string>();
    // Geliştiriciye yazılan hata raporu ve dil adı bilerek Türkçedir.
    string[] skipped = { "ErrorReport.cs", "English.cs", "Theme.cs" };

    foreach (string file in Directory.EnumerateFiles(sources, "*.*", SearchOption.AllDirectories))
    {
        string relative = Path.GetRelativePath(sources, file);

        if (relative.StartsWith("bin") || relative.StartsWith("obj") || skipped.Contains(Path.GetFileName(file)))
            continue;

        if (file.EndsWith(".cs"))
        {
            string code = Regex.Replace(File.ReadAllText(file), @"(?m)^\s*//.*$", "");

            foreach (Match m in Regex.Matches(code, @"L\.[TF]\(\s*""((?:[^""\\\r\n]|\\.)*)"""))
                keys.Add(Regex.Unescape(m.Groups[1].Value));

            code = Regex.Replace(code, @"L\.[TF]\(\s*""(?:[^""\\\r\n]|\\.)*""", "");
            unwrapped.AddRange(Regex.Matches(code, @"""[^""\r\n]*[çğışöüÇĞİŞÖÜ][^""\r\n]*""")
                .Select(m => m.Value).Where(v => v != "\"Türkçe\"").Select(v => relative + " " + v));
        }
        else if (file.EndsWith(".xaml"))
        {
            string markup = Regex.Replace(File.ReadAllText(file), "(?s)<!--.*?-->", "");

            foreach (Match m in Regex.Matches(markup, @"\{s:T '((?:[^'\\]|\\.)*)'\}"))
                keys.Add(Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\\(.)", "$1"));

            markup = Regex.Replace(markup, @"\{s:T '(?:[^'\\]|\\.)*'\}", "");
            unwrapped.AddRange(Regex.Matches(markup, @"""[^""\r\n]*[çğışöüÇĞİŞÖÜ][^""\r\n]*""")
                .Select(m => relative + " " + m.Value));
        }
    }

    string Holders(string text) => string.Join(",", Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order());

    L.Use("en");
    var untranslated = keys.Where(k => L.T(k) == k).ToList();
    var mismatched = keys.Where(k => Holders(k) != Holders(L.T(k))).ToList();
    // Birleştirilen metinlerde baştaki ve sondaki boşluk kaybolmamalı.
    string Edges(string text) => text[..^text.TrimStart().Length] + "|" + text[text.TrimEnd().Length..];
    mismatched.AddRange(keys.Where(k => Edges(k) != Edges(L.T(k))));
    L.Use("tr");

    foreach (string problem in unwrapped.Concat(untranslated).Concat(mismatched))
        Console.WriteLine("  dil: " + problem);

    Check("metinler bulundu", keys.Count > 400);
    Check("Türkçe metin çeviri dışında kalmaz", unwrapped.Count == 0);
    Check("her metnin İngilizcesi var", untranslated.Count == 0);
    Check("yer tutucular korunur", mismatched.Count == 0);
}
finally
{
    Directory.Delete(temp, recursive: true);
}

Console.WriteLine($"Başarılı: {passed}, başarısız: {failed}");
return failed;

/// <summary>Tek makine bildiren, komutları yalnızca kaydeden sahte reims-ctl.</summary>
sealed class FakeBackend(string folder) : IVmBackend
{
    public Pomona.Models.VmState State = Pomona.Models.VmState.Running;
    public List<string> Commands { get; } = new();
    public string? Error;

    public Task<StatusQueryResult> GetStatesAsync() => Task.FromResult(new StatusQueryResult(
        new Dictionary<string, VmRuntimeStatus>(StringComparer.OrdinalIgnoreCase)
        {
            [folder] = new("ayarlanacak", State, State == Pomona.Models.VmState.Running ? 1 : null)
        }, Error));

    public Task<CommandResult> RunAsync(VmAction action, string name, CancellationToken cancellation) =>
        throw new NotSupportedException();

    public Task<CommandResult> CreateAsync(
        Pomona.Models.CreateVmRequest request, IProgress<string> progress, CancellationToken cancellation) =>
        throw new NotSupportedException();

    public Task<CommandResult> ManageAsync(
        IReadOnlyList<string> arguments, IProgress<string> progress, CancellationToken cancellation)
    {
        Commands.Add(string.Join(" ", arguments));
        return Task.FromResult(new CommandResult(true, null));
    }
}

sealed class FakeGuard : ISystemGuard
{
    public List<string> Calls { get; } = new();
    public void BlockShutdown(string reason) => Calls.Add("beklet " + reason);
    public void AllowShutdown() => Calls.Add("bırak");
    public void KeepAwake(bool on) => Calls.Add("uyanık " + on);
}

/// <summary>Her isteğe aynı baytları döndürür; ağa çıkılmaz.</summary>
sealed class Fixed(byte[] content) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
}
