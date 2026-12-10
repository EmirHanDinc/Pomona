using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Pomona.Services
{
    public record RuntimePackage(string Version, string FileName, Uri Url, long Size, string Sha256);

    /// <summary>
    /// reims-vgpu projesinin yayımladığı resmî Windows paketini (reims-ctl, reims-util, QEMU)
    /// indirir, SHA-256 özetini doğrular ve programın kendi klasörüne açar.
    /// En son sürüm değil, denenmiş sürüm kurulur: projedeki yeni bir yayın Pomona'yı habersiz bozamaz.
    /// Başka kurulumlara ve sanal makinelere dokunmaz.
    /// </summary>
    public class RuntimeInstaller
    {
        public const string ProjectPage = "https://github.com/steelbrain/reims-vgpu";
        private const string CurrentFile = "current.txt";
        private const string PreviousFile = "previous.txt";

        private readonly HttpClient http;
        private readonly string root;

        /// <summary>
        /// Bu bilgisayarda macOS'u kurtarma ekranına kadar açan paket. Yükseltirken adres, boyut ve
        /// özet birlikte yayın sayfasından alınır ve paket yeniden denenir.
        /// </summary>
        public static readonly RuntimePackage Tested = new(
            "2026-12-07.abc5591",
            "reims-vgpu-2026-12-07.abc5591-windows-x86_64.zip",
            new Uri(ProjectPage + "/releases/download/2026-12-07.abc5591/reims-vgpu-2026-12-07.abc5591-windows-x86_64.zip"),
            356_042_276,
            "faf68f83c25261860ee0475a2390127103f7c1293e7c27d6f86a7c8fe2c42b72");

        public RuntimeInstaller(HttpClient http, string root, RuntimePackage? package = null)
        {
            this.http = http;
            this.root = root;
            Package = package ?? Tested;
        }

        /// <summary>Kurulacak paket.</summary>
        public RuntimePackage Package { get; }

        /// <summary>Etkin paketin sürümü; Pomona hiç paket kurmadıysa null.</summary>
        public string? CurrentVersion => Installed(CurrentFile);

        /// <summary>Geri dönülebilecek paket; yoksa null.</summary>
        public string? PreviousVersion =>
            Installed(PreviousFile) is string previous && previous != CurrentVersion ? previous : null;

        public bool IsInstalled(string version) =>
            File.Exists(Path.Combine(root, version, "bin", "reims-ctl.exe")) &&
            File.Exists(Path.Combine(root, version, "qemu", "bin", "qemu-system-x86_64.exe"));

        /// <summary>İndirilmiş bir pakete geçer; şu anki paket geri dönülebilsin diye saklanır.</summary>
        public void Activate(string version)
        {
            if (!IsInstalled(version))
                throw new IOException(L.T("Paket eksik veya silinmiş: ") + version);

            string? current = CurrentVersion;

            if (current != null && current != version)
                File.WriteAllText(Path.Combine(root, PreviousFile), current);

            File.WriteAllText(Path.Combine(root, CurrentFile), version);
        }

        private string? Installed(string pointer)
        {
            try
            {
                string file = Path.Combine(root, pointer);

                if (!File.Exists(file))
                    return null;

                string version = Path.GetFileName(File.ReadAllText(file).Trim());
                return version.Length > 0 && IsInstalled(version) ? version : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Etkin paket klasörü; kurulu değilse var olmayan bir yol.</summary>
        public static string CurrentDirectory(string root)
        {
            string file = Path.Combine(root, CurrentFile);
            string name = "none";

            try
            {
                if (File.Exists(file))
                    name = Path.GetFileName(File.ReadAllText(file).Trim());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            return Path.Combine(root, name);
        }

        /// <param name="percent">İndirme yüzdesi; indirme bitip yüzdesi bilinmeyen adımlar başlayınca -1.</param>
        public async Task InstallAsync(
            RuntimePackage package, IProgress<string> progress, CancellationToken cancellation,
            IProgress<int>? percent = null)
        {
            Directory.CreateDirectory(root);

            // İndirme + açılmış hali için kabaca paketin dört katı yer gerekir.
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;

            if (free < package.Size * 4)
                throw new IOException(L.F("Yetersiz disk alanı: en az {0} MB gerekli.", package.Size * 4 / (1 << 20)));

            string archive = Path.Combine(root, package.FileName + ".partial");
            string staging = Path.Combine(root, package.Version + ".partial");
            string target = Path.Combine(root, package.Version);

            try
            {
                await DownloadAsync(package, archive, progress, percent, cancellation);

                percent?.Report(-1);
                progress.Report(L.T("Dosya doğrulanıyor (SHA-256)…"));

                await using (FileStream stream = File.OpenRead(archive))
                {
                    string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellation));

                    if (!actual.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T("İndirilen dosya doğrulanamadı (SHA-256 uyuşmuyor). Kurulmadı."));
                }

                progress.Report(L.T("Paket açılıyor…"));

                DeleteIfExists(staging);
                await Task.Run(() => ZipFile.ExtractToDirectory(archive, staging), cancellation);

                // Pakette tek bir üst klasör vardır.
                string[] top = Directory.GetDirectories(staging);
                string content = top.Length == 1 && !Directory.Exists(Path.Combine(staging, "bin"))
                    ? top[0]
                    : staging;

                string[] required =
                {
                    Path.Combine("bin", "reims-ctl.exe"),
                    Path.Combine("bin", "reims-util.exe"),
                    Path.Combine("qemu", "bin", "qemu-system-x86_64.exe")
                };

                string? missing = required.FirstOrDefault(file => !File.Exists(Path.Combine(content, file)));

                if (missing is not null)
                    throw new InvalidDataException(L.F("Pakette beklenen dosya yok: {0}", missing));

                cancellation.ThrowIfCancellationRequested();

                // Aynı sürümün yarım kalmış eski klasörü yalnızca programın kendi klasöründedir.
                DeleteIfExists(target);
                Directory.Move(content, target);
                Activate(package.Version);
            }
            finally
            {
                TryCleanup(archive, staging);
            }
        }

        private async Task DownloadAsync(
            RuntimePackage package, string file, IProgress<string> progress, IProgress<int>? percentage,
            CancellationToken cancellation)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, package.Url);
            request.Headers.TryAddWithoutValidation("User-Agent", "setup-client");

            using HttpResponseMessage response = await http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            response.EnsureSuccessStatusCode();

            await using Stream source = await response.Content.ReadAsStreamAsync(cancellation);
            await using FileStream destination = File.Create(file);

            var buffer = new byte[1 << 17];
            long total = 0;
            int lastPercent = -1;
            int read;

            while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellation);
                total += read;

                int percent = package.Size > 0 ? (int)(total * 100 / package.Size) : 0;

                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    percentage?.Report(percent);
                    progress.Report(L.F("İndiriliyor… %{0} ({1} / {2} MB)", percent, total >> 20, package.Size >> 20));
                }
            }
        }

        private static void DeleteIfExists(string directory)
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        private static void TryCleanup(string archive, string staging)
        {
            try
            {
                File.Delete(archive);
                DeleteIfExists(staging);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Geçici dosya kaldıysa bir sonraki kurulum üzerine yazar.
            }
        }
    }
}
