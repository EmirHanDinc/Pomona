using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VMManager.Services
{
    public record RuntimePackage(string Version, string FileName, Uri Url, long Size, string Sha256);

    /// <summary>
    /// reims-vgpu projesinin yayımladığı resmî Windows paketini (reims-ctl, reims-util, QEMU)
    /// indirir, SHA-256 özetini doğrular ve programın kendi klasörüne açar.
    /// Başka kurulumlara ve sanal makinelere dokunmaz.
    /// </summary>
    public class RuntimeInstaller
    {
        public const string ProjectPage = "https://github.com/steelbrain/reims-vgpu";
        private const string LatestRelease = "https://api.github.com/repos/steelbrain/reims-vgpu/releases/latest";
        private const string DownloadPrefix = ProjectPage + "/releases/download/";
        private const string PackageSuffix = "-windows-x86_64.zip";
        private const string CurrentFile = "current.txt";

        private readonly HttpClient http;
        private readonly string root;

        public RuntimeInstaller(HttpClient http, string root)
        {
            this.http = http;
            this.root = root;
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

        public async Task<RuntimePackage> GetLatestAsync(CancellationToken cancellation)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
            request.Headers.TryAddWithoutValidation("User-Agent", "setup-client");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using HttpResponseMessage response = await http.SendAsync(request, cancellation);
            response.EnsureSuccessStatusCode();

            return Parse(await response.Content.ReadAsStringAsync(cancellation));
        }

        public static RuntimePackage Parse(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement release = document.RootElement;
            string version = release.GetProperty("tag_name").GetString() ?? "";

            foreach (JsonElement asset in release.GetProperty("assets").EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? "";

                if (!name.EndsWith(PackageSuffix, StringComparison.Ordinal))
                    continue;

                string url = asset.GetProperty("browser_download_url").GetString() ?? "";
                string digest = asset.TryGetProperty("digest", out JsonElement value)
                    ? value.GetString() ?? ""
                    : "";

                // Doğrulanamayan veya beklenen yerden gelmeyen dosya kurulmaz.
                if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
                    throw new InvalidDataException("Paket adresi beklenen proje sayfasında değil.");

                if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 7 + 64)
                    throw new InvalidDataException("Paketin SHA-256 özeti yayımlanmamış; doğrulanamayan dosya kurulmaz.");

                if (version.Length == 0 || version is "." or ".." ||
                    version.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    name != Path.GetFileName(name))
                {
                    throw new InvalidDataException("Paket sürümü veya adı geçersiz.");
                }

                return new RuntimePackage(
                    version, name, new Uri(url), asset.GetProperty("size").GetInt64(), digest[7..]);
            }

            throw new InvalidDataException("Son sürümde Windows paketi bulunamadı.");
        }

        public async Task InstallAsync(
            RuntimePackage package, IProgress<string> progress, CancellationToken cancellation)
        {
            Directory.CreateDirectory(root);

            // İndirme + açılmış hali için kabaca paketin dört katı yer gerekir.
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;

            if (free < package.Size * 4)
                throw new IOException($"Yetersiz disk alanı: en az {package.Size * 4 / (1 << 20)} MB gerekli.");

            string archive = Path.Combine(root, package.FileName + ".partial");
            string staging = Path.Combine(root, package.Version + ".partial");
            string target = Path.Combine(root, package.Version);

            try
            {
                await DownloadAsync(package, archive, progress, cancellation);

                progress.Report("Dosya doğrulanıyor (SHA-256)…");

                await using (FileStream stream = File.OpenRead(archive))
                {
                    string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellation));

                    if (!actual.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("İndirilen dosya doğrulanamadı (SHA-256 uyuşmuyor). Kurulmadı.");
                }

                progress.Report("Paket açılıyor…");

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
                    throw new InvalidDataException($"Pakette beklenen dosya yok: {missing}");

                cancellation.ThrowIfCancellationRequested();

                // Aynı sürümün yarım kalmış eski klasörü yalnızca programın kendi klasöründedir.
                DeleteIfExists(target);
                Directory.Move(content, target);
                File.WriteAllText(Path.Combine(root, CurrentFile), package.Version);
            }
            finally
            {
                TryCleanup(archive, staging);
            }
        }

        private async Task DownloadAsync(
            RuntimePackage package, string file, IProgress<string> progress, CancellationToken cancellation)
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
                    progress.Report($"İndiriliyor… %{percent} ({total >> 20} / {package.Size >> 20} MB)");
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
