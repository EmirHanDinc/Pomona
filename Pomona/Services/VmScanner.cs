using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pomona.Models;

namespace Pomona.Services
{
    public sealed record ScanResult(
        IReadOnlyList<VirtualMachine> Machines,
        IReadOnlyList<string> Errors);

    /// <summary>Klasörleri salt okunur tarar.</summary>
    public class VmScanner
    {
        private static readonly string[] DiskExtensions =
        {
            ".qcow2", ".qcow", ".img", ".raw", ".vmdk", ".vhdx"
        };

        public ScanResult Scan(IEnumerable<string> locations)
        {
            var machines = new List<VirtualMachine>();
            var errors = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string location in locations)
            {
                if (!Directory.Exists(location))
                    continue;

                var folders = new List<string>();

                try
                {
                    if (IsVirtualMachineFolder(location))
                        folders.Add(location);
                    else
                        folders.AddRange(Directory.GetDirectories(location));
                }
                catch (Exception ex)
                {
                    errors.Add($"{location}: {ex.Message}");
                    continue;
                }

                // Her klasör ayrı ele alınır: birindeki hata diğerlerini kesmez.
                foreach (string folder in folders)
                {
                    try
                    {
                        if (IsBackupFolder(folder) || !IsVirtualMachineFolder(folder))
                            continue;

                        string fullPath = Path.TrimEndingDirectorySeparator(
                            Path.GetFullPath(folder));

                        if (!seen.Add(fullPath))
                            continue;

                        machines.Add(Load(fullPath, errors));
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{folder}: {ex.Message}");
                    }
                }
            }

            return new ScanResult(machines, errors);
        }

        private static VirtualMachine Load(string folder, List<string> errors)
        {
            try
            {
                return VirtualMachine.FromFolder(folder);
            }
            catch (Exception ex)
            {
                errors.Add($"{folder}: {ex.Message}");

                return new VirtualMachine
                {
                    Name = Path.GetFileName(folder),
                    FolderPath = folder,
                    LoadError = L.T("vm.toml okunamadı: ") + ex.Message
                };
            }
        }

        private static bool IsBackupFolder(string path) =>
            Path.GetFileName(Path.TrimEndingDirectorySeparator(path))
                .Contains("backup", StringComparison.OrdinalIgnoreCase);

        private static bool IsVirtualMachineFolder(string folder)
        {
            if (IsBackupFolder(folder))
                return false;

            if (File.Exists(Path.Combine(folder, "vm.toml")) || GuestStore.IsGuestFolder(folder))
                return true;

            return Directory
                .EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Any(file => DiskExtensions.Contains(
                    Path.GetExtension(file),
                    StringComparer.OrdinalIgnoreCase));
        }
    }
}
