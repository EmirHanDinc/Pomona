using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;

namespace Pomona.Services
{
    public sealed record VmRuntimeStatus(string Name, VmState State, int? Pid);

    /// <summary>
    /// Durum sorgusunun sonucu. Error doluysa sorgu başarısızdır.
    /// ByDirectory anahtarı makine klasörünün tam yoludur.
    /// </summary>
    public sealed record StatusQueryResult(
        IReadOnlyDictionary<string, VmRuntimeStatus> ByDirectory,
        string? Error);

    public enum VmAction
    {
        Start,
        /// <summary>Misafirden kapanmasını ister ve süre sınırı olmadan bekler.</summary>
        Shutdown,
        /// <summary>Gücü hemen keser.</summary>
        ForceStop
    }

    public sealed record CommandResult(bool Success, string? Error);

    public interface IVmBackend
    {
        Task<StatusQueryResult> GetStatesAsync();

        /// <summary>
        /// İptal edilirse yalnızca bekleyen reims-ctl süreci sonlandırılır
        /// ve OperationCanceledException fırlatılır.
        /// </summary>
        Task<CommandResult> RunAsync(VmAction action, string name, CancellationToken cancellation);

        /// <summary>
        /// Yeni makine oluşturur (başlatmaz). Çıktı satırları progress'e iletilir.
        /// </summary>
        Task<CommandResult> CreateAsync(
            CreateVmRequest request, IProgress<string> progress, CancellationToken cancellation);

        /// <summary>QEMU başlatmayan yönetim komutları (set, eject, delete, create).</summary>
        Task<CommandResult> ManageAsync(
            IReadOnlyList<string> arguments, IProgress<string> progress,
            CancellationToken cancellation);
    }

    /// <summary>reims-ctl ile konuşur.</summary>
    public class ReimsCtlClient : IVmBackend
    {
        private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(10);

        private readonly string executable;

        public ReimsCtlClient(string executable)
        {
            this.executable = executable;
        }

        public static string[] ArgumentsFor(VmAction action, string name) => action switch
        {
            VmAction.Start => new[] { "start", name },
            // --timeout 0 olmadan reims-ctl süre dolunca gücü keser.
            VmAction.Shutdown => new[] { "stop", name, "--timeout", "0" },
            VmAction.ForceStop => new[] { "stop", name, "--force" },
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        public static string[] ArgumentsFor(CreateVmRequest request)
        {
            var arguments = new List<string>
            {
                "create", request.Name,
                "--cpus", request.Cpus.ToString(CultureInfo.InvariantCulture),
                "--memory", request.MemoryGiB.ToString(CultureInfo.InvariantCulture) + "G",
                "--disk-size", request.DiskGiB.ToString(CultureInfo.InvariantCulture) + "G",
                "--graphics", request.Graphics,
                "--resolution", request.Resolution,
                "--audio", request.Audio ? "true" : "false",
                "--network", request.Network ? "true" : "false"
            };

            if (request.Directory != null)
            {
                arguments.Add("--dir");
                arguments.Add(request.Directory);
            }

            if (request.InstallerPath != null)
            {
                arguments.Add("--installer");
                arguments.Add(request.InstallerPath);
            }
            else
            {
                arguments.Add("--macos");
                arguments.Add(request.MacOsVersion!);

                if (request.Offline)
                    arguments.Add("--offline");
            }

            return arguments.ToArray();
        }

        public Task<CommandResult> CreateAsync(
            CreateVmRequest request, IProgress<string> progress, CancellationToken cancellation) =>
            ManageAsync(ArgumentsFor(request), progress, cancellation);

        public async Task<CommandResult> ManageAsync(
            IReadOnlyList<string> arguments, IProgress<string> progress,
            CancellationToken cancellation)
        {
            try
            {
                // --start verilmediği için süreç ağacında QEMU yoktur;
                // iptalde indirme yardımcıları da birlikte sonlandırılır.
                ProcessOutput output = await ExecuteAsync(
                    arguments.ToArray(), cancellation, progress, killTree: true);

                return output.ExitCode == 0
                    ? new CommandResult(true, null)
                    : new CommandResult(false, Describe(output));
            }
            catch (Exception ex) when (IsLaunchError(ex))
            {
                return new CommandResult(false, L.T("reims-ctl çalıştırılamadı: ") + ex.Message);
            }
        }

        /// <summary>"reims-ctl doctor" çıktısı; yalnızca okur. Çalıştırılamazsa null.</summary>
        public Task<string?> DoctorAsync() => ReadAsync("doctor");

        /// <summary>"reims-ctl gpus" çıktısı; yalnızca okur.</summary>
        public Task<string?> GpusAsync() => ReadAsync("gpus");

        private async Task<string?> ReadAsync(string command)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            try
            {
                // Bir denetim başarısızsa çıkış kodu 1 olur; çıktı yine geçerlidir.
                ProcessOutput output = await ExecuteAsync(new[] { command }, timeout.Token);
                return output.StandardOutput;
            }
            catch (Exception ex) when (ex is OperationCanceledException || IsLaunchError(ex))
            {
                return null;
            }
        }

        public async Task<StatusQueryResult> GetStatesAsync()
        {
            using var timeout = new CancellationTokenSource(QueryTimeout);

            try
            {
                ProcessOutput output = await ExecuteAsync(
                    new[] { "list", "--json" }, timeout.Token);

                return output.ExitCode == 0
                    ? Parse(output.StandardOutput)
                    : Failure(Describe(output));
            }
            catch (OperationCanceledException)
            {
                return Failure(L.T("reims-ctl zamanında yanıt vermedi."));
            }
            catch (Exception ex) when (IsLaunchError(ex))
            {
                return Failure(L.T("reims-ctl çalıştırılamadı: ") + ex.Message);
            }
        }

        public async Task<CommandResult> RunAsync(
            VmAction action, string name, CancellationToken cancellation)
        {
            try
            {
                ProcessOutput output = await ExecuteAsync(
                    ArgumentsFor(action, name), cancellation);

                return output.ExitCode == 0
                    ? new CommandResult(true, null)
                    : new CommandResult(false, Describe(output));
            }
            catch (Exception ex) when (IsLaunchError(ex))
            {
                return new CommandResult(false, L.T("reims-ctl çalıştırılamadı: ") + ex.Message);
            }
        }

        private sealed record ProcessOutput(
            int ExitCode, string StandardOutput, string StandardError);

        private Task<ProcessOutput> ExecuteAsync(
            string[] arguments,
            CancellationToken cancellation,
            IProgress<string>? progress = null,
            bool killTree = false) => Task.Run(async () =>
        {
            if (!File.Exists(executable))
                throw new FileNotFoundException(L.T("reims-ctl bulunamadı: ") + executable);

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = progress != null,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            cancellation.ThrowIfCancellationRequested();

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException(L.T("Süreç başlatılamadı."));

            // Beklenmedik bir soru sorulursa süreç takılmasın.
            if (progress != null)
                process.StandardInput.Close();

            var output = new StringBuilder();
            var error = new StringBuilder();

            Task readers = Task.WhenAll(
                CollectAsync(process.StandardOutput, output, progress),
                CollectAsync(process.StandardError, error, progress));

            try
            {
                await process.WaitForExitAsync(cancellation);
            }
            catch (OperationCanceledException)
            {
                // start/stop için yalnızca reims-ctl sonlandırılır; ağaç (QEMU) değil.
                process.Kill(killTree);
                throw;
            }

            // "start" sonrası QEMU çıktı borularını açık tutabilir:
            // akışın kapanmasını sınırsız bekleme.
            await Task.WhenAny(readers, Task.Delay(TimeSpan.FromSeconds(1)));

            return new ProcessOutput(process.ExitCode, Snapshot(output), Snapshot(error));
        });

        private static async Task CollectAsync(
            StreamReader reader, StringBuilder target, IProgress<string>? progress)
        {
            var buffer = new char[4096];
            var line = new StringBuilder();

            try
            {
                int read;

                while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    lock (target)
                        target.Append(buffer, 0, read);

                    if (progress == null)
                        continue;

                    foreach (char c in buffer.AsSpan(0, read))
                    {
                        if (c is not ('\r' or '\n'))
                        {
                            line.Append(c);
                        }
                        else if (line.Length > 0)
                        {
                            progress.Report(line.ToString());
                            line.Clear();
                        }
                    }
                }
            }
            catch (Exception ex) when (
                ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // Süreç kapatıldıktan sonra akışın kesilmesi beklenen bir durum.
            }
        }

        private static string Snapshot(StringBuilder text)
        {
            lock (text)
                return text.ToString();
        }

        private static string Describe(ProcessOutput output)
        {
            string message = output.StandardError.Trim();

            if (message.Length == 0)
                message = output.StandardOutput.Trim();

            // Hata sonrasındaki uzun örnek listesi kullanıcıya gösterilmez.
            int examples = message.IndexOf("\nExamples:", StringComparison.Ordinal);

            if (examples > 0)
                message = message[..examples].Trim();

            if (message.Length > 1500)
                message = "…" + message[^1500..];

            return L.F("reims-ctl hata verdi (kod {0}): {1}", output.ExitCode, message);
        }

        private static bool IsLaunchError(Exception ex) =>
            ex is Win32Exception or InvalidOperationException or IOException;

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
                    string? name = item.GetProperty("name").GetString();

                    if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(name))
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
                        new VmRuntimeStatus(name, state, pid);
                }
            }
            catch (Exception ex) when (
                ex is JsonException or InvalidOperationException
                    or KeyNotFoundException or FormatException
                    or ArgumentException or NotSupportedException)
            {
                return Failure(L.T("reims-ctl çıktısı anlaşılamadı: ") + ex.Message);
            }

            return new StatusQueryResult(states, null);
        }

        private static StatusQueryResult Failure(string message) =>
            new(new Dictionary<string, VmRuntimeStatus>(), message);
    }
}
