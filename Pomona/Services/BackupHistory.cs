using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Pomona.Services
{
    /// <summary>
    /// Pomona ile alınan son yedeğin tarihi. Pomona'nın kendi klasöründe saklanır;
    /// makine klasörüne bir şey yazılmaz.
    /// </summary>
    public class BackupHistory
    {
        public const int ReminderDays = 30;

        private readonly string? file;
        private readonly Dictionary<string, DateTime> dates = new(StringComparer.OrdinalIgnoreCase);

        public BackupHistory(string? file = null)
        {
            this.file = file;

            try
            {
                if (file != null && File.Exists(file))
                {
                    foreach (string[] parts in File.ReadAllLines(file).Select(l => l.Split('\t')))
                    {
                        if (parts.Length == 2 && DateTime.TryParse(parts[1], CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out DateTime date))
                            dates[parts[0]] = date;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tarih yalnızca hatırlatma içindir.
            }
        }

        /// <summary>Hatırlatma metni; yedek yeterince yeniyse null.</summary>
        public static string? Reminder(DateTime? last, DateTime now)
        {
            if (last == null)
                return L.T("Pomona ile alınmış yedek yok");

            int days = (int)(now - last.Value).TotalDays;
            return days >= ReminderDays ? L.F("Son yedek {0} gün önce", days) : null;
        }

        public DateTime? For(string folder) =>
            dates.TryGetValue(folder, out DateTime date) ? date : null;

        public void Remember(string folder, DateTime date)
        {
            dates[folder] = date;
            Save();
        }

        /// <summary>Aynı klasörde yeni makine oluşturulursa eski tarih unutulur.</summary>
        public void Forget(string folder)
        {
            if (dates.Remove(folder))
                Save();
        }

        private void Save()
        {
            if (file == null)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllLines(file,
                    dates.Select(d => d.Key + "\t" + d.Value.ToString("o", CultureInfo.InvariantCulture)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
