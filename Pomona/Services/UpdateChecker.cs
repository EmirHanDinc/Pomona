using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pomona.Services
{
    public sealed record AppUpdate(
        Version Version, Uri Page, Uri? Setup = null, long Size = 0, string? Sha256 = null);

    /// <summary>
    /// GitHub'daki son sürümü sorar. Bu sınıf hiçbir şey indirmez ve kişisel bilgi göndermez;
    /// ulaşılamazsa sessizce "güncelleme yok" sayılır.
    /// </summary>
    public static class UpdateChecker
    {
        private const string Latest = "https://api.github.com/repos/EmirHanDinc/Pomona/releases/latest";
        private const string PagePrefix = "https://github.com/EmirHanDinc/Pomona/releases/";
        private const string AssetPrefix = PagePrefix + "download/";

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

        // Yalnızca projenin kendi yayınındaki, özeti bildirilen kurulum dosyası indirilebilir.
        private static AppUpdate WithSetup(AppUpdate update, JsonElement release)
        {
            if (!release.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
                return update;

            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = Text(asset, "name");
                string url = Text(asset, "browser_download_url");
                string digest = Text(asset, "digest");

                if (name.StartsWith("Pomona-Setup-", StringComparison.Ordinal) &&
                    name.EndsWith(".exe", StringComparison.Ordinal) &&
                    url.StartsWith(AssetPrefix, StringComparison.Ordinal) &&
                    digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71 &&
                    asset.TryGetProperty("size", out JsonElement size) && size.TryGetInt64(out long bytes))
                {
                    return update with { Setup = new Uri(url), Size = bytes, Sha256 = digest[7..] };
                }
            }

            return update;
        }

        private static string Text(JsonElement element, string property) =>
            element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!
                : "";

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
                    ? WithSetup(new AppUpdate(version, new Uri(page)), release)
                    : null;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
