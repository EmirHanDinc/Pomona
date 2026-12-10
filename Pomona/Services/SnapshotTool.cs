using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pomona.Services
{
    public sealed record SnapshotInfo(string Name, DateTime Date)
    {
        public override string ToString() => $"{Name} · {Date:g}";
    }

    public enum SnapshotAction { Create, Apply, Delete }

    /// <summary>qemu-img check sonucu. Sızıntı yalnızca yer kaplar; bozulma veri kaybıdır.</summary>
    public sealed record DiskCheck(long Corruptions, long Leaks)
    {
        // Çıkış kodları: 0 temiz, 2 bozuk, 3 yalnızca sızıntı. Diğerleri denetimin yapılamadığını gösterir.
        public static DiskCheck Parse(int exitCode, string json)
        {
            if (exitCode is not (0 or 2 or 3))
                throw new IOException(L.T("Disk denetlenemedi."));

            using JsonDocument document = JsonDocument.Parse(json);

            long Count(string name) =>
                document.RootElement.TryGetProperty(name, out JsonElement value) ? value.GetInt64() : 0;

            long corruptions = Count("corruptions");

            return new DiskCheck(exitCode == 2 ? Math.Max(1, corruptions) : corruptions, Count("leaks"));
        }
    }

    /// <summary>
    /// qcow2 iç anlık görüntüleri (qemu-img). Windows'ta QEMU dosya kilidi
    /// kullanmadığı için çağıran, makinenin durduğunu doğrulamak zorundadır.
    /// </summary>
    public class SnapshotTool
    {
        private readonly string executable;

        public SnapshotTool(string executable)
        {
            this.executable = executable;
        }

        public async Task<IReadOnlyList<SnapshotInfo>> ListAsync(string disk)
        {
            string json = await RunAsync("info", "--output=json", disk);
            var snapshots = new List<SnapshotInfo>();

            using JsonDocument document = JsonDocument.Parse(json);

            if (document.RootElement.TryGetProperty("snapshots", out JsonElement items))
            {
                foreach (JsonElement item in items.EnumerateArray())
                {
                    snapshots.Add(new SnapshotInfo(
                        item.GetProperty("name").GetString() ?? "",
                        DateTimeOffset
                            .FromUnixTimeSeconds(item.GetProperty("date-sec").GetInt64())
                            .LocalDateTime));
                }
            }

            return snapshots;
        }

        public Task ChangeAsync(SnapshotAction action, string disk, string name)
        {
            string flag = action switch
            {
                SnapshotAction.Create => "-c",
                SnapshotAction.Apply => "-a",
                SnapshotAction.Delete => "-d",
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };

            return RunAsync("snapshot", flag, name, disk);
        }

        /// <summary>Misafirin gördüğü disk boyutu (bayt).</summary>
        public async Task<long> VirtualSizeAsync(string disk)
        {
            using JsonDocument document = JsonDocument.Parse(await RunAsync("info", "--output=json", disk));

            return document.RootElement.GetProperty("virtual-size").GetInt64();
        }

        /// <summary>Yalnızca büyütür; qemu-img küçültmeyi ayrıca izin istemeden yapmaz.</summary>
        public Task GrowAsync(string disk, int gigabytes) =>
            RunAsync("resize", disk, gigabytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "G");

        /// <summary>Diski yalnızca okur; onarım istenmez.</summary>
        public async Task<DiskCheck> CheckAsync(string disk)
        {
            (int exitCode, string output, string error) = await ExecuteAsync("check", "--output=json", disk);

            if (exitCode is not (0 or 2 or 3))
                throw new IOException(L.T("qemu-img hata verdi: ") + error.Trim());

            return DiskCheck.Parse(exitCode, output);
        }

        private async Task<string> RunAsync(params string[] arguments)
        {
            (int exitCode, string output, string error) = await ExecuteAsync(arguments);

            if (exitCode != 0)
                throw new IOException(L.T("qemu-img hata verdi: ") + error.Trim());

            return output;
        }

        // İptal edilmez: yarıda kesilen yazma disk imajını bozabilir.
        private Task<(int ExitCode, string Output, string Error)> ExecuteAsync(params string[] arguments) => Task.Run(async () =>
        {
            if (!File.Exists(executable))
                throw new IOException(L.T("qemu-img bulunamadı: ") + executable);

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            try
            {
                using Process process = Process.Start(startInfo)
                    ?? throw new IOException(L.T("qemu-img başlatılamadı."));

                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();

                await process.WaitForExitAsync();

                return (process.ExitCode, await output, await error);
            }
            catch (Win32Exception ex)
            {
                throw new IOException(L.T("qemu-img çalıştırılamadı: ") + ex.Message, ex);
            }
        });
    }
}
