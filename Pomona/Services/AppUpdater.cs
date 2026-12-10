using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Pomona.Services
{
    /// <summary>
    /// Yeni sürümün kurulum dosyasını indirir, GitHub'ın bildirdiği SHA-256 özetiyle doğrular
    /// ve sessizce çalıştırır. Kurulum bitince Pomona'yı kurulum dosyası yeniden açar.
    /// </summary>
    public static class AppUpdater
    {
        /// <summary>Bu kopya kurulum dosyasıyla mı kurulmuş? Kaynaktan çalışan kopya güncellenmez.</summary>
        public static bool IsInstalledCopy(string directory) =>
            File.Exists(Path.Combine(directory, "unins000.exe"));

        /// <summary>İndirilen ve özeti tutan kurulum dosyasının yolu.</summary>
        public static async Task<string> DownloadAsync(
            HttpClient http, AppUpdate update, string folder,
            IProgress<int>? percent = null, CancellationToken cancellation = default)
        {
            if (update.Setup == null || update.Sha256 == null)
                throw new InvalidOperationException(L.T("Bu sürümde doğrulanabilir bir kurulum dosyası yok."));

            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, $"Pomona-Setup-{update.Version}.exe");

            using var request = new HttpRequestMessage(HttpMethod.Get, update.Setup);
            request.Headers.TryAddWithoutValidation("User-Agent", "Pomona");

            using HttpResponseMessage response = await http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellation);
            response.EnsureSuccessStatusCode();

            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellation))
            await using (FileStream destination = File.Create(file))
            {
                var buffer = new byte[1 << 17];
                long total = 0;
                int last = -1;
                int read;

                while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellation);
                    total += read;

                    int now = update.Size > 0 ? (int)Math.Min(100, total * 100 / update.Size) : 0;

                    if (now != last)
                        percent?.Report(last = now);
                }
            }

            string actual;

            await using (FileStream stream = File.OpenRead(file))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellation));

            if (!actual.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(file);
                throw new InvalidDataException(L.T("İndirilen dosya doğrulanamadı (SHA-256 uyuşmuyor). Kurulmadı."));
            }

            return file;
        }

        /// <summary>
        /// Kurulumu soru sormadan başlatır; çağıran hemen kapanmalıdır. Programı yeniden açmak
        /// kurulum dosyasının sürümüne bırakılmaz: komut satırı kurulumu bekler, sonra açar.
        /// Kurulum yarıda kalırsa eldeki sürüm açılır.
        /// </summary>
        public static void Run(string setup, string program) =>
            Process.Start(Command(setup, program))?.Dispose();

        public static ProcessStartInfo Command(string setup, string program)
        {
            const string quiet = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /NORESTARTAPPLICATIONS";

            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                // Kurulum klasörü kilitlenmesin.
                WorkingDirectory = Path.GetTempPath(),
                Arguments = $"/s /c \"start \"\" /wait \"{setup}\" {quiet} & start \"\" \"{program}\"\""
            };
        }
    }
}
