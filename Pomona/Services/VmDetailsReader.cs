using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Pomona.Models;

namespace Pomona.Services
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

            if (vm.Guest != null)
                return ReadGuest(vm, folder);

            var sections = new List<DetailSection>
            {
                Section(L.T("GENEL"),
                    (L.T("Profil"), vm.Profile),
                    (L.T("Kapanma süresi (reims-ctl)"), Suffix(Setting(".stop_timeout_secs"), L.T(" sn"))),
                    (L.T("Makine klasörü"), folder)),
                Section(L.T("DONANIM"),
                    (L.T("İşlemci"), vm.CPUs > 0 ? vm.CpuDisplay : ""),
                    (L.T("Bellek"), vm.MemoryMiB > 0 ? vm.MemoryDisplay : ""),
                    (L.T("CPU modeli"), Setting("q35.cpu_model")),
                    (L.T("CPU özellikleri"), Setting("q35.cpu_flags"))),
                Section(L.T("DİSK"),
                    (L.T("Disk dosyası"), vm.Disk),
                    (L.T("Biçim"), Setting(".disk_format")),
                    (L.T("Sanal boyut"), VirtualSize(folder, vm.Disk, Setting(".disk_format"))),
                    (L.T("Ana makinede kapladığı"), vm.DiskFileBytes is long used ? Size(used) : ""),
                    (L.T("Kurulum imajı"), FileState(folder, Setting("q35.installer"), L.T("Takılı değil")))),
                Section(L.T("AĞ, SES VE GÖRÜNTÜ"),
                    (L.T("Ağ"), Toggle(vm, vm.NetworkEnabled)),
                    (L.T("MAC adresi"), Setting("network.mac")),
                    (L.T("Ses"), Toggle(vm, vm.AudioEnabled)),
                    (L.T("Grafik altyapısı"), vm.Graphics),
                    (L.T("Çözünürlük"), vm.Resolution)),
                Section(L.T("FIRMWARE VE ÖNYÜKLEYİCİ"),
                    (L.T("OVMF kodu"), FileState(folder, Setting("q35.firmware_code"), "")),
                    (L.T("OVMF değişkenleri"), FileState(folder, Setting("q35.firmware_vars"), "")),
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

        private static VmDetails ReadGuest(VirtualMachine vm, string folder)
        {
            string iso = vm.Installer;

            var sections = new List<DetailSection>
            {
                Section(L.T("GENEL"),
                    (L.T("İşletim sistemi"), vm.Guest.ToString() ?? ""),
                    (L.T("Makine klasörü"), folder)),
                Section(L.T("DONANIM"),
                    (L.T("İşlemci"), vm.CpuDisplay),
                    (L.T("Bellek"), vm.MemoryDisplay)),
                Section(L.T("DİSK"),
                    (L.T("Disk dosyası"), vm.Disk),
                    (L.T("Sanal boyut"), VirtualSize(folder, vm.Disk, "qcow2")),
                    (L.T("Ana makinede kapladığı"), vm.DiskFileBytes is long used ? Size(used) : ""),
                    (L.T("Kurulum imajı"), iso.Length == 0 ? L.T("Takılı değil") : iso)),
                Section(L.T("AĞ, SES VE GÖRÜNTÜ"),
                    (L.T("Ağ"), Toggle(vm, vm.NetworkEnabled)),
                    (L.T("Ses"), Toggle(vm, vm.AudioEnabled)),
                    (L.T("Grafik altyapısı"), vm.Graphics))
            };

            (string logTitle, string logText) = NewestLog(folder);

            return new VmDetails(
                sections, ReadConfig(Path.Combine(folder, GuestStore.FileName)), logTitle, logText, folder);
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
            !vm.HasConfig ? L.T("Bilinmiyor") : enabled ? L.T("Etkin") : L.T("Devre dışı");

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
                    : L.F("{0} · DOSYA BULUNAMADI", file);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return L.F("{0} · okunamadı", file);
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
                return L.T("Okunamadı");
            }
        }

        private static string ReadConfig(string path)
        {
            if (!File.Exists(path))
                return L.T("Bu klasörde vm.toml yok.");

            try
            {
                using FileStream stream = OpenShared(path);

                if (stream.Length > ConfigMaxBytes)
                    return L.T("vm.toml beklenenden büyük; gösterilmiyor.");

                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return L.T("vm.toml okunamadı: ") + ex.Message;
            }
        }

        private static (string Title, string Text) NewestLog(string? directory)
        {
            string title = L.T("GÜNLÜK");

            if (directory == null)
                return (title, L.T("Günlük klasörü yok."));

            try
            {
                FileInfo? newest = new DirectoryInfo(directory)
                    .GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();

                if (newest == null)
                    return (title, L.T("Henüz günlük dosyası yok."));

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
                    text.Length == 0 ? L.T("Günlük boş.") : text.TrimEnd());
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return (title, L.T("Günlük okunamadı: ") + ex.Message);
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
