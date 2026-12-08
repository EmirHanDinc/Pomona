using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pomona.Services
{
    public sealed record AppUpdate(Version Version, Uri Page);

    /// <summary>
    /// GitHub'daki son sürümü sorar. Hiçbir şey indirmez ve kişisel bilgi göndermez;
    /// ulaşılamazsa sessizce "güncelleme yok" sayılır.
    /// </summary>
    public static class UpdateChecker
    {
        private const string Latest = "https://api.github.com/repos/EmirHanDinc/Pomona/releases/latest";
        private const string PagePrefix = "https://github.com/EmirHanDinc/Pomona/releases/";

        public static async Task<AppUpdate?> CheckAsync(HttpClient http, Version current)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
                request.Headers.TryAddWithoutValidation("User-Agent", "Pomona");
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

                using HttpResponseMessage response = await http.SendAsync(request);

                return response.IsSuccessStatusCode
                    ? Parse(await response.Content.ReadAsStringAsync(), current)
                    : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return null;
            }
        }

        /// <summary>Yayın daha yeni bir sürümse bilgisi, değilse veya anlaşılamıyorsa null.</summary>
        public static AppUpdate? Parse(string json, Version current)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement release = document.RootElement;

                string tag = release.GetProperty("tag_name").GetString() ?? "";
                string page = release.GetProperty("html_url").GetString() ?? "";

                // Tarayıcıda yalnızca projenin kendi yayın sayfası açılır.
                return Version.TryParse(tag.TrimStart('v'), out Version? version) &&
                       version > new Version(current.Major, current.Minor, Math.Max(current.Build, 0)) &&
                       page.StartsWith(PagePrefix, StringComparison.Ordinal)
                    ? new AppUpdate(version, new Uri(page))
                    : null;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
