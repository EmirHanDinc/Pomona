using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VMManager.Models;

namespace VMManager.Services
{
    public sealed record DetailRow(string Label, string Value);

    public sealed record DetailSection(string Title, IReadOnlyList<DetailRow> Rows);

    public sealed record VmDetails(
        IReadOnlyList<DetailSection> Sections,
        string ConfigText,
        string LogTitle,
        string LogText,
        string? LogDirectory);

    /// <summary>
    /// Bir makinenin ayrıntılarını toplar. Hiçbir dosyaya yazmaz; disk dosyasından
    /// yalnızca qcow2 başlığındaki sanal boyutu okur.
    /// </summary>
    public static class VmDetailsReader
    {
        private const int LogTailBytes = 32 * 1024;
        private const int ConfigMaxBytes = 256 * 1024;

        public static VmDetails Read(VirtualMachine vm)
        {
            string folder = vm.FolderPath;
            string Setting(string key) => vm.Settings.GetValueOrDefault(key, "");

            var sections = new List<DetailSection>
            {
                Section("GENEL",
                    ("Profil", vm.Profile),
                    ("Kapanma süresi (reims-ctl)", Suffix(Setting(".stop_timeout_secs"), " sn")),
                    ("Makine klasörü", folder)),
                Section("DONANIM",
                    ("İşlemci", vm.CPUs > 0 ? vm.CpuDisplay : ""),
                    ("Bellek", vm.MemoryMiB > 0 ? vm.MemoryDisplay : ""),
                    ("CPU modeli", Setting("q35.cpu_model")),
                    ("CPU özellikleri", Setting("q35.cpu_flags"))),
                Section("DİSK",
                    ("Disk dosyası", vm.Disk),
                    ("Biçim", Setting(".disk_format")),
                    ("Sanal boyut", VirtualSize(folder, vm.Disk, Setting(".disk_format"))),
                    ("Ana makinede kapladığı", vm.DiskFileBytes is long used ? Size(used) : ""),
                    ("Kurulum imajı", FileState(folder, Setting("q35.installer"), "Takılı değil"))),
                Section("AĞ, SES VE GÖRÜNTÜ",
                    ("Ağ", Toggle(vm, vm.NetworkEnabled)),
                    ("MAC adresi", Setting("network.mac")),
                    ("Ses", Toggle(vm, vm.AudioEnabled)),
                    ("Grafik altyapısı", vm.Graphics),
                    ("Çözünürlük", vm.Resolution)),
                Section("FIRMWARE VE ÖNYÜKLEYİCİ",
                    ("OVMF kodu", FileState(folder, Setting("q35.firmware_code"), "")),
                    ("OVMF değişkenleri", FileState(folder, Setting("q35.firmware_vars"), "")),
                    ("OpenCore", FileState(folder, Setting("q35.opencore"), "")))
            };

            string? logDirectory = Path.Combine(folder, "logs");

            if (!Directory.Exists(logDirectory))
                logDirectory = null;

            (string logTitle, string logText) = NewestLog(logDirectory);

            return new VmDetails(
                sections,
                ReadConfig(Path.Combine(folder, "vm.toml")),
                logTitle,
                logText,
                logDirectory);
        }

        private static DetailSection Section(
            string title, params (string Label, string Value)[] rows) =>
            new(title, rows
                .Select(r => new DetailRow(
                    r.Label, string.IsNullOrWhiteSpace(r.Value) ? "—" : r.Value))
                .ToList());

        private static string Suffix(string value, string suffix) =>
            value.Length == 0 ? "" : value + suffix;

        private static string Toggle(VirtualMachine vm, bool enabled) =>
            !vm.HasConfig ? "Bilinmiyor" : enabled ? "Etkin" : "Devre dışı";

        private static string Size(long bytes) =>
            bytes >= 1L << 30
                ? $"{bytes / (double)(1L << 30):0.#} GB"
                : $"{bytes / (double)(1L << 20):0.#} MB";

        private static string FileState(string folder, string file, string whenEmpty)
        {
            if (file.Length == 0)
                return whenEmpty;

            try
            {
                var info = new FileInfo(Path.Combine(folder, file));

                return info.Exists
                    ? $"{file} · {Size(info.Length)}"
                    : $"{file} · DOSYA BULUNAMADI";
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return $"{file} · okunamadı";
            }
        }

        private static string VirtualSize(string folder, string disk, string format)
        {
            if (disk.Length == 0)
                return "";

            try
            {
                using FileStream stream = OpenShared(Path.Combine(folder, disk));

                if (format == "raw")
                    return Size(stream.Length);

                Span<byte> header = stackalloc byte[32];
                stream.ReadExactly(header);

                // qcow2: "QFI\xfb" imzası, 24. bayttan itibaren sanal boyut.
                return BinaryPrimitives.ReadUInt32BigEndian(header) == 0x514649FB
                    ? Size(BinaryPrimitives.ReadInt64BigEndian(header[24..]))
                    : "";
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return "Okunamadı";
            }
        }

        private static string ReadConfig(string path)
        {
            if (!File.Exists(path))
                return "Bu klasörde vm.toml yok.";

            try
            {
                using FileStream stream = OpenShared(path);

                if (stream.Length > ConfigMaxBytes)
                    return "vm.toml beklenenden büyük; gösterilmiyor.";

                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return "vm.toml okunamadı: " + ex.Message;
            }
        }

        private static (string Title, string Text) NewestLog(string? directory)
        {
            const string title = "GÜNLÜK";

            if (directory == null)
                return (title, "Günlük klasörü yok.");

            try
            {
                FileInfo? newest = new DirectoryInfo(directory)
                    .GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();

                if (newest == null)
                    return (title, "Henüz günlük dosyası yok.");

                using FileStream stream = OpenShared(newest.FullName);

                bool truncated = stream.Length > LogTailBytes;

                if (truncated)
                    stream.Seek(-LogTailBytes, SeekOrigin.End);

                using var reader = new StreamReader(stream, Encoding.UTF8);
                string text = reader.ReadToEnd();

                // Ortadan başlanan ilk yarım satır atılır.
                if (truncated)
                    text = text[(text.IndexOf('\n') + 1)..];

                return (
                    $"{title} · {newest.Name} · {newest.LastWriteTime:g}",
                    text.Length == 0 ? "Günlük boş." : text.TrimEnd());
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return (title, "Günlük okunamadı: " + ex.Message);
            }
        }

        // Altyapının dosyaya yazmasını engellemeyecek şekilde salt okunur açar.
        private static FileStream OpenShared(string path) =>
            new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        private static bool IsFileError(Exception ex) =>
            ex is IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException;
    }
}
