using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;

namespace Pomona.Services
{
    public enum GuestOs
    {
        Linux,
        Windows
    }

    /// <summary>Linux veya Windows makinesinin ayarları; makine klasöründeki guest.json.</summary>
    public sealed class GuestConfig
    {
        public string Name { get; set; } = "";

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public GuestOs Os { get; set; }

        public int Cpus { get; set; } = 2;
        public int MemoryMiB { get; set; } = 4096;
        public int DiskGiB { get; set; } = 64;
        public bool Network { get; set; } = true;
        public bool Audio { get; set; }

        /// <summary>Takılı kurulum ISO'su; çıkarılmışsa boş.</summary>
        public string Iso { get; set; } = "";
    }

    /// <summary>guest.json okuma/yazma ve Pomona'nın kendi makine klasörü.</summary>
    public static class GuestStore
    {
        public const string FileName = "guest.json";

        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        /// <summary>Linux ve Windows makinelerinin klasörü (reims-ctl'in klasöründen ayrıdır).</summary>
        public static string Root { get; set; } = Path.Combine(
            AppPaths.DataFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            "guests");

        public static string FolderOf(string name) => Path.Combine(Root, name);

        public static bool IsGuestFolder(string folder) => File.Exists(Path.Combine(folder, FileName));

        public static GuestConfig? Read(string folder)
        {
            try
            {
                string path = Path.Combine(folder, FileName);

                if (!File.Exists(path))
                    return null;

                var config = JsonSerializer.Deserialize<GuestConfig>(File.ReadAllText(path), Options);

                if (config == null)
                    return null;

                if (config.Name.Length == 0)
                    config.Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

                return config;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static void Write(string folder, GuestConfig config)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FileName);
            string temporary = path + ".tmp";

            File.WriteAllText(temporary, JsonSerializer.Serialize(config, Options));
            File.Move(temporary, path, overwrite: true);
        }

        public static IEnumerable<string> Folders()
        {
            if (!Directory.Exists(Root))
                return Array.Empty<string>();

            return Directory.GetDirectories(Root).Where(IsGuestFolder).ToArray();
        }
    }

    /// <summary>Konuk makinenin QEMU komut satırı. Yalnızca argüman üretir; hiçbir şeye dokunmaz.</summary>
    public static class GuestCommand
    {
        /// <summary>edk2'nin değişken deposunun boyutu (528 KiB).</summary>
        public const int VarsBytes = 540672;

        // Boş edk2 değişken deposunun biçim başlıkları; kalanı 0xFF'tir. Tamamen 0xFF dosyayı OVMF reddeder.
        // Değerler reims-ctl'in yeni bir makine için yaptığı OVMF_VARS.fd'den alındı (edk2, BSD-2-Clause-Patent).
        private static readonly (int Offset, string Hex)[] VarsHeaders =
        {
            (0x0, "000000000000000000000000000000008d2bf1ff96768b4ca9852747075b4f5000400800000000005f465648fffe04004800afb80000000284000000001000000000000000000000782cf3aa7b949a43a1802e144ec37792b8ff03005afe000000000000"),
            (0x41000, "2b29589e687c7d49a0ce6500fd9f1b952caf2c64feffffffe00f000000000000")
        };

        /// <summary>Hiç değişken içermeyen, biçimli bir UEFI değişken deposu.</summary>
        public static byte[] NewVarsStore()
        {
            var store = new byte[VarsBytes];
            Array.Fill(store, (byte)0xFF);

            foreach ((int offset, string hex) in VarsHeaders)
                Convert.FromHexString(hex).CopyTo(store, offset);

            return store;
        }

        public static string Escape(string path) => path.Replace(",", ",,");

        public static string DiskFile(string folder) => Path.Combine(folder, "disk.qcow2");
        public static string VarsFile(string folder) => Path.Combine(folder, "vars.fd");
        public static string PidFile(string folder) => Path.Combine(folder, "qemu.pid");
        public static string LogFile(string folder) => Path.Combine(folder, "qemu.log");

        /// <summary>Bu makinenin soketlerinin ortak ön eki (geçici klasörde).</summary>
        public static string SocketPrefix(string folder) =>
            "pomona-" + Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..12] + "-";

        /// <summary>
        /// Her başlatmada yeni bir QMP soketi, geçici klasörde. Soket makine klasörüne konmaz: AppData altında
        /// soket dosyaları bağlanamaz ve silinemez hâle geliyor, bu da makinenin silinmesini engelliyordu.
        /// Zorla kapatılan QEMU'nun bıraktığı soket dosyası da bir sonraki başlatmayı engellemesin diye ad her seferinde yenidir.
        /// </summary>
        public static string NewSocketFile(string folder) =>
            Path.Combine(Path.GetTempPath(), SocketPrefix(folder) + Guid.NewGuid().ToString("N")[..8] + ".sock");

        /// <summary>Çalışan makinenin kullandığı soket; makine çalışmıyorsa null.</summary>
        public static string? LiveSocket(string folder) =>
            GuestRunner.RunningPid(folder, out _) is int pid && QmpClient.CommandLine(pid) is string line
                ? QmpClient.SocketPath(line)
                : null;

        /// <summary>Önceki başlatmalardan kalan soket dosyalarını silmeyi dener; silinemeyen yok sayılır.</summary>
        public static void CleanOldSockets(string folder)
        {
            try
            {
                foreach (string old in Directory.EnumerateFiles(Path.GetTempPath(), SocketPrefix(folder) + "*.sock"))
                {
                    try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

                File.Delete(Path.Combine(folder, "qmp.sock"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        public static List<string> Arguments(
            GuestConfig config, string folder, string firmwareFolder, string display = "gtk,zoom-to-fit=off")
        {
            bool windows = config.Os == GuestOs.Windows;

            var args = new List<string>
            {
                "-name", config.Name,
                "-machine", "q35,accel=whpx",
                "-cpu", "Skylake-Client-noTSX-IBRS,+ssse3,+sse4.2,+popcnt,+aes,+xsave,+xsaveopt",
                "-smp", config.Cpus.ToString(CultureInfo.InvariantCulture),
                "-m", config.MemoryMiB.ToString(CultureInfo.InvariantCulture),
                "-drive", "if=pflash,format=raw,unit=0,readonly=on,file=" +
                    Escape(Path.Combine(firmwareFolder, "edk2-x86_64-code.fd")),
                "-drive", "if=pflash,format=raw,unit=1,file=" + Escape(VarsFile(folder)),
                "-drive", "if=none,id=disk0,format=qcow2,file=" + Escape(DiskFile(folder))
            };

            // Windows kendi sürücüleriyle (NVMe, e1000e, VGA) kurulur; Linux virtio kullanır.
            args.AddRange(new[]
            {
                "-device", windows
                    ? "nvme,drive=disk0,serial=pomona0,bootindex=2"
                    : "virtio-blk-pci,drive=disk0,bootindex=2"
            });

            if (config.Iso.Length > 0)
            {
                args.AddRange(new[]
                {
                    "-drive", "if=none,id=cd0,media=cdrom,readonly=on,file=" + Escape(config.Iso),
                    "-device", "ide-cd,drive=cd0,bus=ide.0,bootindex=1"
                });
            }

            if (config.Network)
            {
                args.AddRange(new[]
                {
                    "-netdev", "user,id=net0",
                    "-device", (windows ? "e1000e" : "virtio-net-pci") + ",netdev=net0"
                });
            }
            else
            {
                args.AddRange(new[] { "-nic", "none" });
            }

            args.AddRange(new[]
            {
                "-device", "VGA,vgamem_mb=64",
                "-device", "qemu-xhci",
                "-device", "usb-tablet",
                "-device", "usb-kbd",
                "-display", display
            });

            if (config.Audio)
            {
                args.AddRange(new[]
                {
                    "-audiodev", "dsound,id=snd0",
                    "-device", "intel-hda",
                    "-device", "hda-duplex,audiodev=snd0"
                });
            }

            if (windows)
                args.AddRange(new[] { "-rtc", "base=localtime" });

            args.AddRange(new[]
            {
                "-boot", "menu=off",
                "-monitor", "none",
                "-serial", "none",
                "-qmp", "unix:" + NewSocketFile(folder) + ",server=on,wait=off",
                "-pidfile", PidFile(folder)
            });

            return args;
        }
    }

    /// <summary>Konuk makineleri başlatır, durdurur ve ayarlarını değiştirir.</summary>
    public sealed class GuestRunner
    {
        private readonly string qemuSystem;
        private readonly string qemuImg;

        public GuestRunner(string qemuSystem, string qemuImg)
        {
            this.qemuSystem = qemuSystem;
            this.qemuImg = qemuImg;
        }

        /// <summary>QEMU ekran türü; yalnızca testlerde "none" yapılır.</summary>
        public string Display { get; set; } = "gtk,zoom-to-fit=off";

        private string FirmwareFolder =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(qemuSystem)!, "..", "share"));

        public bool Has(string name) => Directory.Exists(GuestStore.Root) &&
            VmNames.IsValidGuest(name) && GuestStore.IsGuestFolder(GuestStore.FolderOf(name));

        /// <summary>Disk ve değişken deposu yoksa yapar; var olana dokunmaz.</summary>
        public async Task<CommandResult> CreateFilesAsync(GuestConfig config, CancellationToken cancellation)
        {
            string folder = GuestStore.FolderOf(config.Name);

            try
            {
                Directory.CreateDirectory(folder);

                if (!File.Exists(GuestCommand.VarsFile(folder)))
                {
                    File.WriteAllBytes(GuestCommand.VarsFile(folder), GuestCommand.NewVarsStore());
                }

                if (!File.Exists(GuestCommand.DiskFile(folder)))
                {
                    var info = new ProcessStartInfo(qemuImg)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };

                    foreach (string argument in new[]
                    {
                        "create", "-f", "qcow2", GuestCommand.DiskFile(folder),
                        config.DiskGiB.ToString(CultureInfo.InvariantCulture) + "G"
                    })
                    {
                        info.ArgumentList.Add(argument);
                    }

                    using Process process = Process.Start(info)!;
                    string error = await process.StandardError.ReadToEndAsync(cancellation);
                    await process.WaitForExitAsync(cancellation);

                    if (process.ExitCode != 0)
                        return new CommandResult(false, L.T("Disk oluşturulamadı: ") + error.Trim());
                }

                GuestStore.Write(folder, config);
                return new CommandResult(true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                return new CommandResult(false, ex.Message);
            }
        }

        // DURUM

        /// <summary>Makinenin QEMU süreci; çalışmıyorsa veya bizim değilse null.</summary>
        public static int? RunningPid(string folder, out bool unverified)
        {
            unverified = false;

            try
            {
                string pidFile = GuestCommand.PidFile(folder);

                if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile).Trim(), out int pid))
                    return null;

                using Process process = Process.GetProcessById(pid);

                if (!process.ProcessName.StartsWith("qemu-system", StringComparison.OrdinalIgnoreCase))
                    return null;

                string? line = QmpClient.CommandLine(pid);

                if (line == null)
                {
                    unverified = true;
                    return null;
                }

                return line.Contains(folder, StringComparison.OrdinalIgnoreCase) ? pid : null;
            }
            catch (Exception ex) when (
                ex is ArgumentException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public IReadOnlyDictionary<string, VmRuntimeStatus> States()
        {
            var states = new Dictionary<string, VmRuntimeStatus>(StringComparer.OrdinalIgnoreCase);

            foreach (string folder in GuestStore.Folders())
            {
                GuestConfig? config = GuestStore.Read(folder);

                if (config == null)
                    continue;

                int? pid = RunningPid(folder, out bool unverified);
                string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

                states[key] = new VmRuntimeStatus(
                    config.Name,
                    pid != null ? VmState.Running : unverified ? VmState.Unknown : VmState.Stopped,
                    pid);
            }

            return states;
        }

        // KOMUTLAR

        public async Task<CommandResult> RunAsync(VmAction action, string name, CancellationToken cancellation)
        {
            string folder = GuestStore.FolderOf(name);
            GuestConfig? config = GuestStore.Read(folder);

            if (config == null)
                return new CommandResult(false, L.T("Makine ayarı okunamadı."));

            return action switch
            {
                VmAction.Start => await StartAsync(config, folder),
                VmAction.Shutdown => await ShutdownAsync(folder, cancellation),
                _ => await ForceStopAsync(folder)
            };
        }

        private async Task<CommandResult> StartAsync(GuestConfig config, string folder)
        {
            if (RunningPid(folder, out _) != null)
                return new CommandResult(true, null);

            if (!File.Exists(qemuSystem))
                return new CommandResult(false, L.T("QEMU bulunamadı: ") + qemuSystem);

            foreach (string file in new[] { GuestCommand.DiskFile(folder), GuestCommand.VarsFile(folder) })
            {
                if (!File.Exists(file))
                    return new CommandResult(false, L.T("Makine dosyası eksik: ") + file);
            }

            if (config.Iso.Length > 0 && !File.Exists(config.Iso))
                return new CommandResult(false, L.T("Kurulum ISO'su bulunamadı: ") + config.Iso);

            try
            {
                File.Delete(GuestCommand.PidFile(folder));
                GuestCommand.CleanOldSockets(folder);

                var info = new ProcessStartInfo(qemuSystem)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    WorkingDirectory = folder
                };

                foreach (string argument in GuestCommand.Arguments(config, folder, FirmwareFolder, Display))
                    info.ArgumentList.Add(argument);

                Process process = Process.Start(info)!;
                var log = new StringBuilder();

                // Uyarılar günlüğe yazılır; süreç ayrıldıktan sonra da akış boşaltılır.
                Task reader = Task.Run(async () =>
                {
                    try
                    {
                        string? line;

                        while ((line = await process.StandardError.ReadLineAsync()) != null)
                        {
                            lock (log)
                                log.AppendLine(line);

                            try { File.AppendAllText(GuestCommand.LogFile(folder), line + Environment.NewLine); }
                            catch (IOException) { }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
                });

                // QEMU kendini hazırlayınca pid dosyasını yazar; erken çıkarsa neden günlüktedir.
                for (int i = 0; i < 60; i++)
                {
                    if (process.HasExited)
                    {
                        await Task.WhenAny(reader, Task.Delay(2000));
                        string text;
                        lock (log)
                            text = log.ToString().Trim();

                        return new CommandResult(false, text.Length > 0
                            ? text
                            : L.F("QEMU {0} koduyla kapandı.", process.ExitCode));
                    }

                    if (File.Exists(GuestCommand.PidFile(folder)))
                        return new CommandResult(true, null);

                    await Task.Delay(250);
                }

                return new CommandResult(false, L.T("QEMU zamanında hazır olmadı."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                return new CommandResult(false, ex.Message);
            }
        }

        private static async Task<CommandResult> ShutdownAsync(string folder, CancellationToken cancellation)
        {
            int? pid = RunningPid(folder, out _);

            if (pid == null)
                return new CommandResult(true, null);

            if (await QmpClient.ExecuteAsync(folder, "system_powerdown", pid) == null)
                return new CommandResult(false, L.T("Kapatma isteği QEMU'ya iletilemedi."));

            // Süre sınırı yok: misafir kapanana kadar beklenir; kullanıcı beklemeyi bırakabilir.
            while (RunningPid(folder, out _) != null)
                await Task.Delay(1000, cancellation);

            return new CommandResult(true, null);
        }

        private static async Task<CommandResult> ForceStopAsync(string folder)
        {
            int? pid = RunningPid(folder, out _);

            if (pid == null)
                return new CommandResult(true, null);

            await QmpClient.ExecuteAsync(folder, "quit", pid);

            for (int i = 0; i < 20 && RunningPid(folder, out _) != null; i++)
                await Task.Delay(250);

            // Yanıt vermiyorsa yalnızca doğrulanmış QEMU süreci sonlandırılır.
            if (RunningPid(folder, out _) is int stuck)
            {
                try
                {
                    using Process process = Process.GetProcessById(stuck);
                    process.Kill();
                    await process.WaitForExitAsync();
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    return new CommandResult(false, ex.Message);
                }
            }

            return new CommandResult(true, null);
        }

        // reims-ctl'deki yönetim komutlarının konuk karşılıkları.

        public async Task<CommandResult> ManageAsync(IReadOnlyList<string> arguments)
        {
            if (arguments.Count < 2)
                return new CommandResult(false, L.T("Komut anlaşılamadı."));

            string verb = arguments[0];
            string name = arguments[1];
            string folder = GuestStore.FolderOf(name);
            GuestConfig? config = GuestStore.Read(folder);

            if (config == null)
                return new CommandResult(false, L.T("Makine ayarı okunamadı."));

            try
            {
                switch (verb)
                {
                    case "resume":
                        return await QmpClient.ExecuteAsync(folder, "cont", RunningPid(folder, out _)) == null
                            ? new CommandResult(false, L.T("Devam ettirilemedi."))
                            : new CommandResult(true, null);

                    case "eject":
                        config.Iso = "";
                        break;

                    case "insert":
                        if (arguments.Count < 3 || !File.Exists(arguments[2]))
                            return new CommandResult(false, L.T("ISO dosyası bulunamadı."));

                        config.Iso = arguments[2];
                        break;

                    case "set":
                        if (RunningPid(folder, out _) != null)
                            return new CommandResult(false, L.T("Önce makineyi kapatın."));

                        if (!Apply(config, arguments.Skip(2).ToArray(), out string? problem))
                            return new CommandResult(false, problem);

                        break;

                    case "delete":
                        return Delete(folder, name, arguments.Contains("--keep-files"));

                    default:
                        return new CommandResult(false, L.T("Bu işlem Linux ve Windows makineleri için desteklenmiyor."));
                }

                GuestStore.Write(folder, config);
                return new CommandResult(true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new CommandResult(false, ex.Message);
            }
        }

        public static bool Apply(GuestConfig config, string[] options, out string? problem)
        {
            problem = null;

            for (int i = 0; i + 1 < options.Length; i += 2)
            {
                string value = options[i + 1];

                switch (options[i])
                {
                    case "--cpus" when int.TryParse(value, out int cpus) && cpus is >= 1 and <= 256:
                        config.Cpus = cpus;
                        break;

                    case "--memory":
                        if (!TryMemory(value, out int memory))
                        {
                            problem = L.T("Bellek değeri anlaşılamadı.");
                            return false;
                        }

                        config.MemoryMiB = memory;
                        break;

                    case "--network":
                        config.Network = value == "true";
                        break;

                    case "--audio":
                        config.Audio = value == "true";
                        break;

                    default:
                        // Konuk makinede karşılığı olmayan (macOS'e özgü) ayarlar yok sayılmaz.
                        problem = L.F("Bu ayar Linux ve Windows makinelerinde yok: {0}", options[i]);
                        return false;
                }
            }

            return true;
        }

        public static bool TryMemory(string text, out int mib)
        {
            mib = 0;

            if (text.Length < 2)
                return false;

            bool gib = text[^1] is 'G' or 'g';

            if (!gib && text[^1] is not ('M' or 'm'))
                return false;

            if (!int.TryParse(text[..^1], out int number) || number <= 0)
                return false;

            mib = gib ? number * 1024 : number;
            return mib is >= 256 and <= 1024 * 1024;
        }

        /// <summary>Yalnızca Pomona'nın kendi klasöründeki, guest.json taşıyan, kapalı bir makineyi siler.</summary>
        private static CommandResult Delete(string folder, string name, bool keepFiles)
        {
            if (keepFiles)
                return new CommandResult(false, L.T("Linux ve Windows makineleri listeden çıkarılamaz; yalnızca dosyalarıyla silinebilir."));

            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(GuestStore.Root));

            if (!VmNames.IsValidGuest(name) ||
                !string.Equals(Path.GetDirectoryName(full), root, StringComparison.OrdinalIgnoreCase) ||
                !GuestStore.IsGuestFolder(full))
            {
                return new CommandResult(false, L.T("Klasör Pomona'nın makine klasörü değil; silinmedi."));
            }

            if (RunningPid(full, out bool unverified) != null || unverified)
                return new CommandResult(false, L.T("Makine çalışıyor veya durumu doğrulanamadı; silinmedi."));

            try
            {
                Directory.Delete(full, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Eski sürümlerin bıraktığı soket dosyaları Windows'ta silinemeyebilir. Önce her şey silinir,
                // sonunda guest.json kaldırılır: makine listeden çıkar, artık dosya kalıntısı zararsızdır.
                foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                             .OrderBy(f => Path.GetFileName(f) == GuestStore.FileName))
                {
                    try { File.Delete(file); } catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
                }

                try { Directory.Delete(full, recursive: true); } catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }

                if (Directory.Exists(full))
                {
                    if (GuestStore.IsGuestFolder(full))
                        return new CommandResult(false, L.F("Makine dosyaları silinemedi: {0}\n\n{1}", full, ex.Message));

                    return new CommandResult(true, null);
                }
            }

            return new CommandResult(true, null);
        }
    }

    /// <summary>reims-ctl'e ve konuk makinelere ortak arka yüz: ad bir konuğa aitse onu işler.</summary>
    public sealed class GuestAwareBackend : IVmBackend
    {
        private readonly IVmBackend reims;
        private readonly GuestRunner guests;

        public GuestAwareBackend(IVmBackend reims, GuestRunner guests)
        {
            this.reims = reims;
            this.guests = guests;
        }

        public async Task<StatusQueryResult> GetStatesAsync()
        {
            StatusQueryResult result = await reims.GetStatesAsync();
            var merged = new Dictionary<string, VmRuntimeStatus>(result.ByDirectory, StringComparer.OrdinalIgnoreCase);

            foreach (var (folder, status) in await Task.Run(guests.States))
                merged[folder] = status;

            return new StatusQueryResult(merged, result.Error);
        }

        public Task<CommandResult> RunAsync(VmAction action, string name, CancellationToken cancellation) =>
            guests.Has(name)
                ? guests.RunAsync(action, name, cancellation)
                : reims.RunAsync(action, name, cancellation);

        public Task<CommandResult> CreateAsync(
            CreateVmRequest request, IProgress<string> progress, CancellationToken cancellation) =>
            reims.CreateAsync(request, progress, cancellation);

        public Task<CommandResult> ManageAsync(
            IReadOnlyList<string> arguments, IProgress<string> progress, CancellationToken cancellation) =>
            arguments.Count > 1 && guests.Has(arguments[1])
                ? guests.ManageAsync(arguments)
                : reims.ManageAsync(arguments, progress, cancellation);
    }
}
