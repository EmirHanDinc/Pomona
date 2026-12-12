using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Pomona.Models;

namespace Pomona.Services
{
    public sealed record VmSettings(
        int Cpus, int MemoryMiB, string Graphics, string Resolution, bool Audio, bool Network,
        int Displays = 1, int SshPort = 0, bool Lan = false,
        bool Borderless = false, int StopTimeout = 90)
    {
        public static VmSettings From(VirtualMachine vm) => new(
            vm.CPUs, vm.MemoryMiB, vm.Graphics, vm.Resolution, vm.AudioEnabled, vm.NetworkEnabled,
            Value(vm, "display.count", 1), Value(vm, "network.ssh_port", 0), MachineLan.Enabled(vm),
            vm.Settings.GetValueOrDefault("display.borderless") == "true",
            Value(vm, ".stop_timeout_secs", 90));

        private static int Value(VirtualMachine vm, string key, int fallback) =>
            int.TryParse(vm.Settings.GetValueOrDefault(key), out int value) ? value : fallback;
    }

    /// <summary>Yönetim işlemlerinin reims-ctl argümanları.</summary>
    public static class ManageCommands
    {
        /// <summary>Yalnızca değişen ayarlar gönderilir; değişiklik yoksa null.</summary>
        public static string[]? Set(
            string name, VmSettings current, VmSettings wanted, string? extraArgs = null)
        {
            var arguments = new List<string> { "set", name };

            if (wanted.Cpus != current.Cpus)
                arguments.AddRange(new[] { "--cpus", Number(wanted.Cpus) });

            if (wanted.MemoryMiB != current.MemoryMiB)
                arguments.AddRange(new[] { "--memory", Memory(wanted.MemoryMiB) });

            if (wanted.Graphics != current.Graphics)
                arguments.AddRange(new[] { "--graphics", wanted.Graphics });

            if (wanted.Resolution != current.Resolution)
                arguments.AddRange(new[] { "--resolution", wanted.Resolution });

            if (wanted.Audio != current.Audio)
                arguments.AddRange(new[] { "--audio", Flag(wanted.Audio) });

            if (wanted.Network != current.Network)
                arguments.AddRange(new[] { "--network", Flag(wanted.Network) });

            if (wanted.Displays != current.Displays)
                arguments.AddRange(new[] { "--displays", Number(wanted.Displays) });

            if (wanted.SshPort != current.SshPort)
                arguments.AddRange(new[] { "--ssh-port", Number(wanted.SshPort) });

            if (wanted.Borderless != current.Borderless)
                arguments.AddRange(new[] { "--borderless", Flag(wanted.Borderless) });

            if (wanted.StopTimeout != current.StopTimeout)
                arguments.AddRange(new[] { "--stop-timeout", Number(wanted.StopTimeout) });

            // "=" biçimi: değer "-" ile başlasa da seçenek sanılmaz.
            if (extraArgs != null)
                arguments.Add("--extra-args=" + extraArgs);

            return arguments.Count > 2 ? arguments.ToArray() : null;
        }

        public static string[] DiskController(string name, string controller) =>
            new[] { "set", name, "--disk-controller", controller };

        public static string[] UpdateOpenCore(string name) => new[] { "update-opencore", name };

        public static string[] Gpu(string name, string gpu) => new[] { "set", name, "--gpu", gpu };

        public static string[] Eject(string name) => new[] { "eject", name };

        public static string[] Insert(string name, string installer) =>
            new[] { "insert", name, installer };

        /// <summary>Kaydı siler, dosyalar yerinde kalır.</summary>
        public static string[] Unregister(string name) =>
            new[] { "delete", name, "--keep-files", "-y" };

        /// <summary>Kaydı ve makine klasörünü kalıcı olarak siler.</summary>
        public static string[] DeleteWithFiles(string name) =>
            new[] { "delete", name, "-y" };

        /// <summary>
        /// Var olan diskin KOPYASIYLA yeni makine. opencore verilirse aynı Mac kimliği
        /// korunur (geri yükleme); verilmezse yeni kimlik üretilir (klon).
        /// </summary>
        public static string[] CreateFromDisk(
            string name, string disk, VmSettings settings,
            string? opencore = null, string? mac = null, string? directory = null)
        {
            var arguments = new List<string>
            {
                "create", name,
                "--disk", disk,
                "--disk-mode", "copy"
            };

            if (directory != null)
                arguments.AddRange(new[] { "--dir", Path.GetFullPath(directory) });

            if (opencore != null)
                arguments.AddRange(new[] { "--opencore", opencore });

            if (!string.IsNullOrWhiteSpace(mac))
                arguments.AddRange(new[] { "--mac", mac });

            // Okunamayan ayarlar için reims-ctl varsayılanları kullanılır.
            if (settings.Cpus > 0)
                arguments.AddRange(new[] { "--cpus", Number(settings.Cpus) });

            if (settings.MemoryMiB > 0)
                arguments.AddRange(new[] { "--memory", Memory(settings.MemoryMiB) });

            if (settings.Graphics.Length > 0)
                arguments.AddRange(new[] { "--graphics", settings.Graphics });

            if (settings.Resolution.Length > 0)
                arguments.AddRange(new[] { "--resolution", settings.Resolution });

            arguments.AddRange(new[] { "--audio", Flag(settings.Audio) });
            arguments.AddRange(new[] { "--network", Flag(settings.Network) });

            return arguments.ToArray();
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Memory(int mib) =>
            mib % 1024 == 0 ? Number(mib / 1024) + "G" : Number(mib) + "M";

        private static string Flag(bool value) => value ? "true" : "false";
    }
}
