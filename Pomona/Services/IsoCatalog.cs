using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pomona.Services
{
    /// <summary>İndirilebilecek bir kurulum ISO'su; adres, boyut ve varsa SHA-256 özeti.</summary>
    public sealed record IsoOffer(
        string Title, GuestOs Os, string Url, string FileName, string? Sha256, long Size, string? Note);

    /// <summary>Katalogdaki bir kaynak. Güncel sürüm her seferinde kaynağın kendi listesinden bulunur.</summary>
    public sealed record IsoSource(
        string Title, GuestOs Os, Func<HttpClient, CancellationToken, Task<IsoOffer>> Resolve, string? Page = null)
    {
        /// <summary>Kaynağın sabit bir indirme adresi yoksa (Microsoft'un Pro ISO'su): kullanıcı bu sayfadan indirir.</summary>
        public bool IsManual => Page != null;
    }

    /// <summary>
    /// Bilinen resmî kaynaklardan en güncel ISO'yu bulur: Linux için dağıtımın yayımladığı SHA-256
    /// listesi, Windows için Microsoft Değerlendirme Merkezi'nin kalıcı bağlantısı. Adres yazılı
    /// tutulmaz; yalnızca kaynağın kendi listesinde adı geçen dosya indirilir.
    /// </summary>
    public static class IsoCatalog
    {
        private const string UbuntuBase = "https://releases.ubuntu.com/24.04/";
        private const string DebianBase = "https://cdimage.debian.org/debian-cd/current/amd64/iso-cd/";
        private const string AlpineBase = "https://dl-cdn.alpinelinux.org/alpine/latest-stable/releases/x86_64/";

        public static IReadOnlyList<IsoSource> All => new[]
        {
            new IsoSource("Ubuntu Desktop 24.04 LTS", GuestOs.Linux, (http, token) =>
                ResolveListedAsync(http, "Ubuntu Desktop 24.04 LTS", UbuntuBase, "SHA256SUMS",
                    new Regex(@"^ubuntu-[\d.]+-desktop-amd64\.iso$"), null, token)),
            new IsoSource("Debian (netinst)", GuestOs.Linux, (http, token) =>
                ResolveListedAsync(http, "Debian (netinst)", DebianBase, "SHA256SUMS",
                    new Regex(@"^debian-[\d.]+-amd64-netinst\.iso$"),
                    L.T("Debian netinst kurulum sırasında paketleri internetten indirir; ağ açık olmalı."), token)),
            new IsoSource(L.T("Alpine Linux (küçük, deneme için)"), GuestOs.Linux, ResolveAlpineAsync),
            new IsoSource(L.T("Windows 11 Pro (Microsoft sayfasından, lisans gerekir)"), GuestOs.Windows,
                (_, _) => throw new InvalidOperationException("manual"),
                "https://www.microsoft.com/software-download/windows11"),
            new IsoSource(L.T("Windows 10 Pro (Microsoft sayfasından, lisans gerekir)"), GuestOs.Windows,
                (_, _) => throw new InvalidOperationException("manual"),
                "https://www.microsoft.com/software-download/windows10ISO"),
            new IsoSource(L.T("Windows 11 Enterprise (90 gün deneme)"), GuestOs.Windows, (http, token) =>
                ResolveFixedAsync(http, L.T("Windows 11 Enterprise (90 gün deneme)"),
                    "https://go.microsoft.com/fwlink/p/?LinkID=2334167&clcid=0x409&culture=en-us&country=US", token)),
            new IsoSource(L.T("Windows 10 Enterprise (90 gün deneme)"), GuestOs.Windows, (http, token) =>
                ResolveFixedAsync(http, L.T("Windows 10 Enterprise (90 gün deneme)"),
                    "https://go.microsoft.com/fwlink/p/?LinkID=2208844&clcid=0x409&culture=en-us&country=US", token))
        };

        public static IEnumerable<IsoSource> For(GuestOs os) => All.Where(s => s.Os == os);

        /// <summary>"özet *dosya" veya "özet  dosya" satırlarından kalıpla eşleşenleri, en yeni sürüm başta olacak biçimde verir.</summary>
        public static IReadOnlyList<(string Hash, string File)> ParseChecksums(string text, Regex pattern)
        {
            var found = new List<(string Hash, string File)>();

            foreach (string line in text.Split('\n'))
            {
                Match match = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(\S+)$");

                if (match.Success && pattern.IsMatch(match.Groups[2].Value))
                    found.Add((match.Groups[1].Value.ToLowerInvariant(), match.Groups[2].Value));
            }

            return found
                .OrderByDescending(f => VersionKey(f.File), Comparer<long[]>.Create(CompareKeys))
                .ToArray();
        }

        /// <summary>Alpine'in latest-releases.yaml dosyasından "alpine-virt" kaydının dosya adı, boyutu ve özeti.</summary>
        public static (string File, long Size, string Hash)? ParseAlpine(string yaml)
        {
            string? file = null;
            long size = 0;
            string? hash = null;
            bool virt = false;

            foreach (string raw in yaml.Split('\n'))
            {
                string line = raw.Trim().TrimStart('-').Trim();

                if (line.StartsWith("flavor:", StringComparison.Ordinal))
                {
                    if (virt && file != null && hash != null)
                        return (file, size, hash);

                    virt = line.Substring(7).Trim() == "alpine-virt";
                    file = null;
                    hash = null;
                    size = 0;
                }
                else if (virt && line.StartsWith("iso:", StringComparison.Ordinal))
                    file = line.Substring(4).Trim();
                else if (virt && line.StartsWith("size:", StringComparison.Ordinal))
                    long.TryParse(line.Substring(5).Trim(), out size);
                else if (virt && line.StartsWith("sha256:", StringComparison.Ordinal))
                    hash = line.Substring(7).Trim().ToLowerInvariant();
            }

            return virt && file != null && hash != null && hash.Length == 64 ? (file, size, hash) : null;
        }

        private static long[] VersionKey(string file) =>
            Regex.Matches(file, @"\d+").Select(m => long.TryParse(m.Value, out long v) ? v : 0).ToArray();

        private static int CompareKeys(long[]? a, long[]? b)
        {
            a ??= Array.Empty<long>();
            b ??= Array.Empty<long>();

            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                long x = i < a.Length ? a[i] : 0;
                long y = i < b.Length ? b[i] : 0;

                if (x != y)
                    return x.CompareTo(y);
            }

            return 0;
        }

        private static async Task<IsoOffer> ResolveListedAsync(
            HttpClient http, string title, string baseUrl, string listName, Regex pattern, string? note, CancellationToken token)
        {
            string text = await http.GetStringAsync(baseUrl + listName, token);
            var candidates = ParseChecksums(text, pattern);

            // En yeni dosya sunucudan kalkmış olabilir; yanıt veren ilk dosya alınır.
            foreach ((string hash, string file) in candidates)
            {
                (string? url, long size) = await ProbeAsync(http, baseUrl + file, token);

                if (url != null)
                    return new IsoOffer(title, GuestOs.Linux, url, file, hash, size, note);
            }

            throw new InvalidOperationException(L.T("Güncel ISO bulunamadı. Kaynak şu an yanıt vermiyor olabilir."));
        }

        private static async Task<IsoOffer> ResolveAlpineAsync(HttpClient http, CancellationToken token)
        {
            string yaml = await http.GetStringAsync(AlpineBase + "latest-releases.yaml", token);
            var entry = ParseAlpine(yaml)
                ?? throw new InvalidOperationException(L.T("Güncel ISO bulunamadı. Kaynak şu an yanıt vermiyor olabilir."));

            (string? url, long size) = await ProbeAsync(http, AlpineBase + entry.File, token);

            if (url == null)
                throw new InvalidOperationException(L.T("Güncel ISO bulunamadı. Kaynak şu an yanıt vermiyor olabilir."));

            return new IsoOffer(L.T("Alpine Linux (küçük, deneme için)"), GuestOs.Linux, url, entry.File, entry.Hash,
                size > 0 ? size : entry.Size, null);
        }

        private static async Task<IsoOffer> ResolveFixedAsync(
            HttpClient http, string title, string link, CancellationToken token)
        {
            (string? url, long size) = await ProbeAsync(http, link, token);

            if (url == null)
                throw new InvalidOperationException(L.T("Güncel ISO bulunamadı. Kaynak şu an yanıt vermiyor olabilir."));

            string file = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath));

            return new IsoOffer(title, GuestOs.Windows, url, file, null, size,
                L.T("Microsoft'un değerlendirme sürümüdür: 90 gün kullanılır, Microsoft'un değerlendirme koşulları geçerlidir. Microsoft dosya özetini yayımlamadığı için yalnızca boyut doğrulanır."));
        }

        /// <summary>Yönlendirmeleri izler; dosya varsa son adresini ve boyutunu verir.</summary>
        private static async Task<(string? Url, long Size)> ProbeAsync(HttpClient http, string url, CancellationToken token)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using HttpResponseMessage response = await http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, token);

                if (!response.IsSuccessStatusCode)
                    return (null, 0);

                return (response.RequestMessage?.RequestUri?.ToString() ?? url,
                    response.Content.Headers.ContentLength ?? 0);
            }
            catch (HttpRequestException)
            {
                return (null, 0);
            }
        }
    }

    /// <summary>ISO'yu verilen klasöre indirir, özetini veya boyutunu doğrular. Yarım dosya kalmaz.</summary>
    public static class IsoDownloader
    {
        public static string DefaultFolder { get; set; } = Path.Combine(
            AppPaths.DataFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), "isos");

        public static async Task<string> DownloadAsync(
            HttpClient http, IsoOffer offer, string folder,
            IProgress<int>? percent = null, CancellationToken cancellation = default)
        {
            string name = Path.GetFileName(offer.FileName);

            if (name.Length == 0 || name != offer.FileName || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(L.T("Kaynak geçersiz bir dosya adı bildirdi. İndirilmedi."));
            }

            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, name);
            string part = file + ".part";

            // Daha önce indirilmiş ve doğrulanan dosya yeniden indirilmez.
            if (File.Exists(file) && await VerifyAsync(file, offer, cancellation))
            {
                percent?.Report(100);
                return file;
            }

            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

            if (offer.Size > 0 && free < offer.Size + (256L << 20))
                throw new IOException(L.T("ISO için diskte yeterli boş yer yok."));

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, offer.Url);
                using HttpResponseMessage response = await http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellation);
                response.EnsureSuccessStatusCode();

                long total = offer.Size > 0 ? offer.Size : response.Content.Headers.ContentLength ?? 0;

                await using (Stream source = await response.Content.ReadAsStreamAsync(cancellation))
                await using (FileStream destination = File.Create(part))
                {
                    var buffer = new byte[1 << 18];
                    long done = 0;
                    int last = -1;
                    int read;

                    while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
                    {
                        await destination.WriteAsync(buffer.AsMemory(0, read), cancellation);
                        done += read;

                        int now = total > 0 ? (int)Math.Min(99, done * 100 / total) : 0;

                        if (now != last)
                            percent?.Report(last = now);
                    }
                }

                if (!await VerifyAsync(part, offer, cancellation))
                    throw new InvalidDataException(L.T("İndirilen dosya doğrulanamadı. ISO kaydedilmedi."));

                File.Move(part, file, true);
                percent?.Report(100);
                return file;
            }
            catch
            {
                try { File.Delete(part); } catch (IOException) { }
                throw;
            }
        }

        /// <summary>Özet biliniyorsa SHA-256, bilinmiyorsa yalnızca boyut karşılaştırılır.</summary>
        public static async Task<bool> VerifyAsync(string path, IsoOffer offer, CancellationToken cancellation = default)
        {
            var info = new FileInfo(path);

            if (!info.Exists || info.Length == 0)
                return false;

            if (offer.Sha256 == null)
                return offer.Size > 0 && info.Length == offer.Size;

            await using FileStream stream = File.OpenRead(path);
            string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellation));
            return actual.Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase);
        }
    }
}
