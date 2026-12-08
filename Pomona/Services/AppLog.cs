using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;

namespace Pomona.Services
{
    public enum LogLevel
    {
        Info,
        Warning,
        Error
    }

    public sealed record LogEntry(DateTime? Time, LogLevel Level, string Source, string Message)
    {
        public string TimeText => Time?.ToString("dd.MM HH:mm:ss", CultureInfo.InvariantCulture) ?? "";

        public string LevelText => Level switch
        {
            LogLevel.Error => L.T("Hata"),
            LogLevel.Warning => L.T("Uyarı"),
            _ => L.T("Bilgi")
        };
    }

    /// <summary>Uygulama günlüğü. Dosya yolu yoksa yalnızca bellekte tutulur.</summary>
    public class AppLog
    {
        private const int Keep = 2000;
        private const long RotateBytes = 1 << 20;
        private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        private readonly string? file;
        private readonly List<LogEntry> entries = new();

        public AppLog(string? file = null)
        {
            this.file = file;

            if (file == null)
                return;

            try
            {
                if (File.Exists(file))
                    entries.AddRange(File.ReadLines(file).TakeLast(Keep).Select(ParseStored).OfType<LogEntry>());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        public string? FilePath => file;

        public event EventHandler? Added;

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (entries)
                    return entries.ToArray();
            }
        }

        public void Info(string source, string message) => Add(LogLevel.Info, source, message);
        public void Warn(string source, string message) => Add(LogLevel.Warning, source, message);
        public void Error(string source, string message) => Add(LogLevel.Error, source, message);

        private void Add(LogLevel level, string source, string message)
        {
            var entry = new LogEntry(DateTime.Now, level, Flatten(source), Flatten(message));

            lock (entries)
            {
                entries.Add(entry);

                if (entries.Count > Keep)
                    entries.RemoveAt(0);

                Write(entry);
            }

            Added?.Invoke(this, EventArgs.Empty);
        }

        private void Write(LogEntry entry)
        {
            if (file == null)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);

                var info = new FileInfo(file);

                if (info.Exists && info.Length > RotateBytes)
                    File.Move(file, file + ".1", overwrite: true);

                File.AppendAllText(file, string.Join('\t',
                    entry.Time!.Value.ToString(TimeFormat, CultureInfo.InvariantCulture),
                    entry.Level, entry.Source, entry.Message) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Günlük yazılamaması uygulamayı durdurmamalı.
            }
        }

        private static string Flatten(string text) =>
            text.Replace("\r", "").Replace("\n", " ⏎ ").Replace('\t', ' ');

        private static LogEntry? ParseStored(string line)
        {
            string[] parts = line.Split('\t', 4);

            return parts.Length == 4 &&
                   DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture,
                       DateTimeStyles.None, out DateTime time) &&
                   Enum.TryParse(parts[1], out LogLevel level)
                ? new LogEntry(time, level, parts[2], parts[3])
                : null;
        }

        /// <summary>Sanal makinenin günlük dosyasının sonu; yazan sürece engel olmaz.</summary>
        public static IReadOnlyList<LogEntry> ReadMachineLog(string path, string source)
        {
            const int tail = 256 * 1024;

            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            bool truncated = stream.Length > tail;

            if (truncated)
                stream.Seek(-tail, SeekOrigin.End);

            using var reader = new StreamReader(stream, Encoding.UTF8);
            string[] lines = reader.ReadToEnd().Split('\n');

            // Ortadan başlanan ilk yarım satır atılır.
            return lines.Skip(truncated ? 1 : 0)
                .Select(l => l.TrimEnd('\r'))
                .Where(l => l.Length > 0)
                .Select(l => new LogEntry(null, Guess(l), source, l))
                .ToList();
        }

        // QEMU satırlarında seviye alanı yoktur; metinden tahmin edilir.
        private static LogLevel Guess(string line) =>
            line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("fail", StringComparison.OrdinalIgnoreCase)
                ? LogLevel.Error
                : line.Contains("warn", StringComparison.OrdinalIgnoreCase)
                    ? LogLevel.Warning
                    : LogLevel.Info;
    }

    /// <summary>reims-ctl'e giden işlemleri ve sonuçlarını günlüğe yazar.</summary>
    public class LoggingBackend : IVmBackend
    {
        private const string Source = "reims-ctl";

        private readonly IVmBackend inner;
        private readonly AppLog log;
        private string? lastQueryError;

        public LoggingBackend(IVmBackend inner, AppLog log)
        {
            this.inner = inner;
            this.log = log;
        }

        public async Task<StatusQueryResult> GetStatesAsync()
        {
            StatusQueryResult result = await inner.GetStatesAsync();

            // Sorgu 5 saniyede bir çalışır: yalnızca değişiklik yazılır.
            if (result.Error != lastQueryError)
            {
                if (result.Error != null)
                    log.Error(Source, L.T("Durum sorgusu başarısız: ") + result.Error);
                else
                    log.Info(Source, L.T("Durum sorgusu yeniden çalışıyor."));

                lastQueryError = result.Error;
            }

            return result;
        }

        public Task<CommandResult> RunAsync(VmAction action, string name, CancellationToken cancellation) =>
            Track(string.Join(' ', ReimsCtlClient.ArgumentsFor(action, name)),
                () => inner.RunAsync(action, name, cancellation));

        public Task<CommandResult> CreateAsync(
            CreateVmRequest request, IProgress<string> progress, CancellationToken cancellation) =>
            Track(string.Join(' ', ReimsCtlClient.ArgumentsFor(request)),
                () => inner.CreateAsync(request, progress, cancellation));

        public Task<CommandResult> ManageAsync(
            IReadOnlyList<string> arguments, IProgress<string> progress, CancellationToken cancellation) =>
            Track(string.Join(' ', arguments), () => inner.ManageAsync(arguments, progress, cancellation));

        private async Task<CommandResult> Track(string command, Func<Task<CommandResult>> run)
        {
            log.Info(Source, L.T("Çalıştırılıyor: ") + command);

            try
            {
                CommandResult result = await run();

                if (result.Success)
                    log.Info(Source, L.T("Tamamlandı: ") + command);
                else
                    log.Error(Source, L.F("Başarısız: {0} · {1}", command, result.Error));

                return result;
            }
            catch (OperationCanceledException)
            {
                log.Warn(Source, L.T("İptal edildi: ") + command);
                throw;
            }
        }
    }
}
