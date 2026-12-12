using System.Text.RegularExpressions;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pomona.Models
{
    public class VirtualMachine
    {
        public string Name { get; set; } = "";
        public string FolderPath { get; set; } = "";
        public string Profile { get; set; } = "";
        public int CPUs { get; set; }
        public int MemoryMiB { get; set; }
        public string Disk { get; set; } = "";
        public string Graphics { get; set; } = "";
        public string Resolution { get; set; } = "";
        public bool AudioEnabled { get; set; }
        public bool NetworkEnabled { get; set; }

        /// <summary>vm.toml bulundu ve okunabildi.</summary>
        public bool HasConfig { get; set; }

        /// <summary>Disk dosyasının ana makinede kapladığı boyut.</summary>
        public long? DiskFileBytes { get; set; }

        /// <summary>Yapılandırma okunamadıysa hata açıklaması.</summary>
        public string? LoadError { get; set; }

        /// <summary>vm.toml'daki tüm değerler; anahtar "bölüm.ad" biçimindedir.</summary>
        public Dictionary<string, string> Settings { get; } = new();

        /// <summary>Takılı kurulum imajının yolu; yoksa boş.</summary>
        public string Installer => Settings.GetValueOrDefault("q35.installer", "");

        /// <summary>Linux veya Windows makinesiyse işletim sistemi; macOS için null.</summary>
        public Pomona.Services.GuestOs? Guest { get; set; }

        /// <summary>Biliniyorsa "macOS Tahoe" gibi.</summary>
        public string? MacVersion { get; set; }

        public string MemoryDisplay =>
            MemoryMiB > 0 ? $"{MemoryMiB / 1024.0:0.#} GB" : "—";

        public string CpuDisplay =>
            CPUs > 0 ? $"{CPUs} vCPU" : "—";

        public string DiskDisplay
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Disk))
                    return "—";

                return DiskFileBytes is long bytes
                    ? $"{Disk} · {bytes / (1024.0 * 1024 * 1024):0.#} GB"
                    : Disk;
            }
        }

        public static VirtualMachine FromFolder(string folder)
        {
            var vm = new VirtualMachine
            {
                FolderPath = folder,
                Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
            };

            if (Pomona.Services.GuestStore.Read(folder) is Pomona.Services.GuestConfig guest)
            {
                vm.Name = guest.Name;
                vm.Guest = guest.Os;
                vm.Profile = "q35-x86_64";
                vm.CPUs = guest.Cpus;
                vm.MemoryMiB = guest.MemoryMiB;
                vm.Disk = "disk.qcow2";
                vm.Graphics = "VGA";
                vm.AudioEnabled = guest.Audio;
                vm.NetworkEnabled = guest.Network;
                vm.HasConfig = true;
                vm.Settings["q35.installer"] = guest.Iso;
                vm.DiskFileBytes = TryGetFileSize(folder, vm.Disk);
                return vm;
            }

            string configPath = Path.Combine(folder, "vm.toml");

            if (!File.Exists(configPath))
                return vm;

            // Basit okuyucu: genel amaçlı bir TOML ayrıştırıcısı değildir.
            string section = "";

            bool inExtraArgs = false;

            foreach (string originalLine in ReadSharedLines(configPath))
            {
                string line = originalLine.Trim();

                if (line.Length == 0 || line.StartsWith('#'))
                    continue;

                if (inExtraArgs || section.Length == 0 && line.StartsWith("extra_args", StringComparison.Ordinal))
                {
                    inExtraArgs = !ReadStrings(line, vm.ExtraArgs);
                    continue;
                }

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line[1..^1];
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator < 0)
                    continue;

                string key = line[..separator].Trim();
                string value = line[(separator + 1)..].Trim();

                value = value.Trim('"', '\'');

                vm.Settings[$"{section}.{key}"] = value;

                switch ($"{section}.{key}")
                {
                    case ".name":
                        if (!string.IsNullOrWhiteSpace(value))
                            vm.Name = value;
                        break;
                    case ".profile":
                        vm.Profile = value;
                        break;
                    case ".cpus":
                        int.TryParse(value, out int cpus);
                        vm.CPUs = cpus;
                        break;
                    case ".memory_mib":
                        int.TryParse(value, out int memory);
                        vm.MemoryMiB = memory;
                        break;
                    case ".disk":
                        vm.Disk = value;
                        break;
                    case ".graphics":
                        vm.Graphics = value;
                        break;
                    case "display.resolution":
                        vm.Resolution = value;
                        break;
                    case "audio.enabled":
                        vm.AudioEnabled = value.Equals(
                            "true", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "network.enabled":
                        vm.NetworkEnabled = value.Equals(
                            "true", StringComparison.OrdinalIgnoreCase);
                        break;
                }
            }

            vm.HasConfig = true;
            vm.DiskFileBytes = TryGetFileSize(folder, vm.Disk);

            return vm;
        }

        /// <summary>vm.toml'daki ek QEMU argümanları.</summary>
        public List<string> ExtraArgs { get; } = new();

        /// <returns>Dizi bu satırda kapanıyorsa true.</returns>
        private static bool ReadStrings(string line, List<string> into)
        {
            bool closed = false;

            foreach (Match match in Regex.Matches(line, "\"((?:\\\\.|[^\"\\\\])*)\"|'([^']*)'|(\\])"))
            {
                if (match.Groups[3].Success)
                    closed = true;
                else
                    into.Add(match.Groups[2].Success
                        ? match.Groups[2].Value
                        : Regex.Replace(match.Groups[1].Value, "\\\\([\"\\\\])", "$1"));
            }

            return closed;
        }

        // Dosyayı, altyapının yazmasını engellemeyecek şekilde salt okunur açar.
        private static string[] ReadSharedLines(string path)
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            using var reader = new StreamReader(stream);

            return reader.ReadToEnd().Split('\n');
        }

        // Yalnızca dosya bilgisine bakar; disk dosyası açılmaz.
        private static long? TryGetFileSize(string folder, string disk)
        {
            if (string.IsNullOrWhiteSpace(disk))
                return null;

            try
            {
                var info = new FileInfo(Path.Combine(folder, disk));
                return info.Exists ? info.Length : null;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException
                    or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
