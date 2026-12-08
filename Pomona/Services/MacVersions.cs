using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pomona.Services
{
    /// <summary>
    /// Makinelerin macOS sürümü. vm.toml bunu tutmaz: installer dosyasının adından veya
    /// oluşturma sırasındaki seçimden öğrenilir ve Pomona'nın kendi klasöründe saklanır.
    /// Makine klasörüne bir şey yazılmaz.
    /// </summary>
    public class MacVersions
    {
        private static readonly Regex InstallerName = new(
            @"macOS-(Tahoe|Sequoia|Sonoma|Ventura)(?:-(\d+(?:\.\d+)*))?", RegexOptions.IgnoreCase);

        private readonly string? file;
        private readonly Dictionary<string, string> versions = new(StringComparer.OrdinalIgnoreCase);

        public MacVersions(string? file = null)
        {
            this.file = file;

            try
            {
                if (file != null && File.Exists(file))
                {
                    foreach (string[] parts in File.ReadAllLines(file).Select(l => l.Split('\t')))
                    {
                        if (parts.Length == 2)
                            versions[parts[0]] = parts[1];
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sürüm yalnızca bilgi amaçlıdır.
            }
        }

        /// <summary>"macOS Tahoe 26.7.3" gibi; dosya adından anlaşılmıyorsa null.</summary>
        public static string? FromInstaller(string? path)
        {
            Match match = InstallerName.Match(Path.GetFileName(path ?? ""));

            if (!match.Success)
                return null;

            string name = char.ToUpperInvariant(match.Groups[1].Value[0]) + match.Groups[1].Value[1..].ToLowerInvariant();
            return match.Groups[2].Success ? $"macOS {name} {match.Groups[2].Value}" : $"macOS {name}";
        }

        /// <summary>
        /// Bilinen sürüm. İlk öğrenilen korunur: kurulumdan sonra takılan başka bir imaj
        /// makinedeki sistemi değiştirmez.
        /// </summary>
        public string? For(string folder, string? installer)
        {
            if (versions.TryGetValue(folder, out string? known))
                return known;

            if (FromInstaller(installer) is not string found)
                return null;

            Remember(folder, found);
            return found;
        }

        public void Remember(string folder, string version)
        {
            versions[folder] = version;
            Save();
        }

        /// <summary>Aynı klasörde yeni makine oluşturulursa eski sürüm unutulur.</summary>
        public void Forget(string folder)
        {
            if (versions.Remove(folder))
                Save();
        }

        private void Save()
        {
            if (file == null)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllLines(file, versions.Select(v => v.Key + "\t" + v.Value));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
