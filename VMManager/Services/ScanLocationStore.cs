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

        public ScanLocationStore(string settingsFile, IEnumerable<string> defaultLocations)
        {
            this.settingsFile = settingsFile;

            foreach (string path in defaultLocations)
                Add(path);
        }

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

            foreach (string path in File.ReadAllLines(settingsFile))
                Add(path.Trim());
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllLines(settingsFile, locations);
        }
    }
}
