using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VMManager.Services
{
    /// <summary>Tarama konumlarını tutar ve scan-locations.txt dosyasında saklar.</summary>
    public class ScanLocationStore
    {
        private readonly string settingsFile;
        private readonly List<string> locations = new();
        private readonly string[] defaults;

        public ScanLocationStore(string settingsFile, IEnumerable<string> defaultLocations)
        {
            this.settingsFile = settingsFile;

            defaults = defaultLocations.ToArray();
            RestoreDefaults();
        }

        public void RestoreDefaults()
        {
            foreach (string path in defaults)
                Add(path);
        }

        /// <summary>Yalnızca listeden çıkarır; klasöre dokunmaz.</summary>
        public bool Remove(string path) =>
            locations.RemoveAll(l => l.Equals(path, StringComparison.OrdinalIgnoreCase)) > 0;

        public static ScanLocationStore CreateDefault() =>
            new(AppPaths.ScanLocationsFile, AppPaths.DefaultScanLocations);

        public IReadOnlyList<string> Locations => locations;

        public bool Add(string path)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                locations.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            locations.Add(path);
            return true;
        }

        public void Load()
        {
            if (!File.Exists(settingsFile))
                return;

            // Kayıtlı liste tamdır: kaldırılan varsayılanlar geri gelmez.
            string[] saved = File.ReadAllLines(settingsFile);
            locations.Clear();

            foreach (string path in saved)
                Add(path.Trim());
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllLines(settingsFile, locations);
        }
    }
}
