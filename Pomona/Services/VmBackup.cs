using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Models;

namespace Pomona.Services
{
    /// <summary>Durmuş bir makinenin klasörünü kopyalar. Kaynağa yazmaz.</summary>
    public static class VmBackup
    {
        /// <summary>Yedekteki dosyaların SHA-256 listesi.</summary>
        public const string Manifest = "pomona-checksums.sha256";

        // Çalışma anına ait dosyalar yedeğe alınmaz; liste her yedekte yeniden yazılır.
        private static readonly string[] Skipped = { "qemu.pid", "qmp.sock", Manifest };

        /// <returns>Oluşturulan yedek klasörü.</returns>
        public static Task<string> CopyAsync(
            VirtualMachine vm, string destinationRoot,
            IProgress<string> progress, CancellationToken cancellation) => Task.Run(async () =>
        {
            string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vm.FolderPath));
            string root = Path.GetFullPath(destinationRoot);

            if (IsInside(root, source))
                throw new IOException(L.T("Yedek, makinenin kendi klasörünün içine alınamaz."));

            RequireInFolder(vm, source);

            // Ad "backup" içerdiği için tarama bu klasörü makine saymaz.
            string target = Path.Combine(
                root, $"{Path.GetFileName(source)}-backup-{DateTime.Now:yyyyMMdd-HHmmss}");
            string partial = target + ".partial";

            if (Directory.Exists(target) || Directory.Exists(partial))
                throw new IOException(L.T("Yedek klasörü zaten var: ") + target);

            List<FileInfo> files = new DirectoryInfo(source)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(f => !Skipped.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                .ToList();

            long total = files.Sum(f => f.Length);
            long free = new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace;

            if (total > free)
                throw new IOException(
                    L.F("Hedefte yer yok: {0:0.#} GB gerekiyor, {1:0.#} GB boş.", total / 1e9, free / 1e9));

            try
            {
                Directory.CreateDirectory(partial);

                var buffer = new byte[4 * 1024 * 1024];
                long done = 0;
                int shown = -1;
                var sums = new List<string>();

                foreach (FileInfo file in files)
                {
                    string destination = Path.Combine(
                        partial, Path.GetRelativePath(source, file.FullName));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                    await using var input = new FileStream(
                        file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    await using var output = new FileStream(
                        destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);

                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    int read;

                    while ((read = await input.ReadAsync(buffer, cancellation)) > 0)
                    {
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellation);
                        done += read;

                        int percent = total == 0 ? 100 : (int)Math.Min(100, done * 100 / total);

                        if (percent != shown)
                        {
                            shown = percent;
                            progress.Report(L.F("Kopyalanıyor: %{0} · {1}", percent, file.Name));
                        }
                    }

                    sums.Add(Convert.ToHexString(hash.GetHashAndReset()) + "  " +
                        Path.GetRelativePath(source, file.FullName));
                }

                await File.WriteAllLinesAsync(Path.Combine(partial, Manifest), sums, cancellation);
                Directory.Move(partial, target);
                return target;
            }
            catch
            {
                // Yalnızca bu işlemin oluşturduğu yarım klasör silinir.
                try
                {
                    if (Directory.Exists(partial))
                        Directory.Delete(partial, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    progress.Report(L.T("Yarım yedek silinemedi: ") + partial);
                }

                throw;
            }
        });

        /// <summary>
        /// Yedek alındıktan sonra bozulan, değişen veya kaybolan dosyalar.
        /// Listesi olmayan (eski) yedeklerde null.
        /// </summary>
        public static Task<IReadOnlyList<string>?> VerifyAsync(
            string folder, IProgress<string> progress, CancellationToken cancellation) =>
            Task.Run<IReadOnlyList<string>?>(async () =>
        {
            string manifest = Path.Combine(folder, Manifest);

            if (!File.Exists(manifest))
                return null;

            var changed = new List<string>();

            foreach (string line in await File.ReadAllLinesAsync(manifest, cancellation))
            {
                if (line.Length == 0)
                    continue;

                // "64 onaltılık hane, iki boşluk, göreli yol"
                string name = line.Length > 66 ? line[66..] : line;
                string path = Path.Combine(folder, name);

                if (line.Length <= 66 || !IsInside(path, folder) || !File.Exists(path))
                {
                    changed.Add(name);
                    continue;
                }

                progress.Report(L.F("Yedek doğrulanıyor: {0}", name));

                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellation));

                if (!actual.Equals(line[..64], StringComparison.OrdinalIgnoreCase))
                    changed.Add(name);
            }

            return changed;
        });

        public static bool IsInside(string path, string folder)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

            return full.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(
                       parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        // Klasör dışındaki bir disk kopyalanmayacağı için yedek eksik kalırdı.
        private static void RequireInFolder(VirtualMachine vm, string folder)
        {
            if (!vm.HasConfig || vm.Disk.Length == 0)
                throw new IOException(L.T("vm.toml içinde disk bilgisi yok; yedek alınmadı."));

            foreach (string key in new[]
                     { ".disk", "q35.opencore", "q35.firmware_code", "q35.firmware_vars" })
            {
                string value = vm.Settings.GetValueOrDefault(key, "");

                if (value.Length == 0)
                    continue;

                string path = Path.Combine(folder, value);

                if (!IsInside(path, folder) || !File.Exists(path))
                    throw new IOException(
                        L.F("\"{0}\" makine klasörünün içinde bulunamadı; yedek alınmadı.", value));
            }
        }
    }
}
