
using System;
using System.IO;

namespace VMManager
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

        public string MemoryDisplay =>
            $"{MemoryMiB / 1024.0:0.#} GB";

        public string CpuDisplay =>
            $"{CPUs} vCPU";

        public static VirtualMachine FromFolder(string folder)
        {
            var vm = new VirtualMachine
            {
                FolderPath = folder
            };

            string configPath = Path.Combine(folder, "vm.toml");

            if (!File.Exists(configPath))
                return vm;

            string section = "";

            foreach (string originalLine in File.ReadAllLines(configPath))
            {
                string line = originalLine.Trim();

                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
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

                switch ($"{section}.{key}")
                {
                    case ".name":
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

            if (string.IsNullOrWhiteSpace(vm.Name))
                vm.Name = Path.GetFileName(folder);

            return vm;
        }
    }
}
