using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VMManager.Models;

namespace VMManager.Services
{
    public sealed record VmRuntimeStatus(VmState State, int? Pid);

    /// <summary>
    /// Durum sorgusunun sonucu. Error doluysa sorgu başarısızdır.
    /// ByDirectory anahtarı makine klasörünün tam yoludur.
    /// </summary>
    public sealed record StatusQueryResult(
        IReadOnlyDictionary<string, VmRuntimeStatus> ByDirectory,
        string? Error);

    public interface IVmStatusSource
    {
        Task<StatusQueryResult> GetStatesAsync();
    }

    /// <summary>
    /// reims-ctl ile konuşur. Yalnızca salt okunur "list --json" komutunu çalıştırır.
    /// </summary>
    public class ReimsCtlClient : IVmStatusSource
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly string executable;

        public ReimsCtlClient(string executable)
        {
            this.executable = executable;
        }

        public Task<StatusQueryResult> GetStatesAsync() => Task.Run(QueryAsync);

        private async Task<StatusQueryResult> QueryAsync()
        {
            if (!File.Exists(executable))
                return Failure("reims-ctl bulunamadı: " + executable);

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.ArgumentList.Add("list");
            startInfo.ArgumentList.Add("--json");

            try
            {
                using var process = Process.Start(startInfo)
                    ?? throw new InvalidOperationException("Süreç başlatılamadı.");

                using var cancellation = new CancellationTokenSource(Timeout);

                Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation.Token);
                Task<string> error = process.StandardError.ReadToEndAsync(cancellation.Token);

                try
                {
                    await process.WaitForExitAsync(cancellation.Token);

                    if (process.ExitCode != 0)
                    {
                        return Failure(
                            $"reims-ctl hata verdi (kod {process.ExitCode}): {(await error).Trim()}");
                    }

                    return Parse(await output);
                }
                catch (OperationCanceledException)
                {
                    // Yalnızca kendi başlattığımız sorgu süreci sonlandırılır.
                    process.Kill();
                    return Failure("reims-ctl zamanında yanıt vermedi.");
                }
            }
            catch (Exception ex) when (
                ex is Win32Exception or InvalidOperationException or IOException)
            {
                return Failure("reims-ctl çalıştırılamadı: " + ex.Message);
            }
        }

        public static StatusQueryResult Parse(string json)
        {
            var states = new Dictionary<string, VmRuntimeStatus>(
                StringComparer.OrdinalIgnoreCase);

            try
            {
                using JsonDocument document = JsonDocument.Parse(json);

                foreach (JsonElement item in document.RootElement.EnumerateArray())
                {
                    string? directory = item.GetProperty("dir").GetString();

                    if (string.IsNullOrWhiteSpace(directory))
                        continue;

                    // Tanımadığımız bir durum metni "Bilinmiyor" sayılır.
                    VmState state = item.GetProperty("state").GetString() switch
                    {
                        "running" => VmState.Running,
                        "stopped" => VmState.Stopped,
                        _ => VmState.Unknown
                    };

                    int? pid =
                        item.TryGetProperty("pid", out JsonElement value) &&
                        value.ValueKind == JsonValueKind.Number
                            ? value.GetInt32()
                            : null;

                    states[Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))] =
                        new VmRuntimeStatus(state, pid);
                }
            }
            catch (Exception ex) when (
                ex is JsonException or InvalidOperationException
                    or KeyNotFoundException or FormatException
                    or ArgumentException or NotSupportedException)
            {
                return Failure("reims-ctl çıktısı anlaşılamadı: " + ex.Message);
            }

            return new StatusQueryResult(states, null);
        }

        private static StatusQueryResult Failure(string message) =>
            new(new Dictionary<string, VmRuntimeStatus>(), message);
    }
}
