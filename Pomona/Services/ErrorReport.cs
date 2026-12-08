using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pomona.Services
{
    /// <summary>Raporda gizlenecek kişisel bilgiler.</summary>
    public sealed record Identity(string ProfilePath, string UserName, string MachineName)
    {
        public static Identity Current => new(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.UserName,
            Environment.MachineName);
    }

    /// <summary>Hata kaydına eklenecek tek metin dosyası. Hiçbir yere gönderilmez.</summary>
    public static class ErrorReport
    {
        private const int AppLines = 300;
        private const int MachineLines = 80;

        public static string Build(
            string version,
            string windows,
            IEnumerable<string> hardware,
            IEnumerable<LogEntry> application,
            IEnumerable<(string Name, IEnumerable<LogEntry> Entries)> machines,
            Identity identity)
        {
            var text = new StringBuilder();

            text.AppendLine("Pomona hata raporu");
            text.AppendLine($"Pomona {version} · Windows {windows}");

            text.AppendLine().AppendLine("== Bilgisayar ==");
            foreach (string line in hardware)
                text.AppendLine(line);

            text.AppendLine().AppendLine("== Uygulama günlüğü ==");
            foreach (LogEntry entry in application.TakeLast(AppLines))
                text.AppendLine($"{entry.TimeText} {entry.LevelText} {entry.Source}: {entry.Message}");

            foreach ((string name, IEnumerable<LogEntry> entries) in machines)
            {
                text.AppendLine().AppendLine($"== {name} ==");
                foreach (LogEntry entry in entries.TakeLast(MachineLines))
                    text.AppendLine(entry.Message);
            }

            return Redact(text.ToString(), identity);
        }

        /// <summary>Kullanıcı klasörü, kullanıcı ve bilgisayar adı ile e-posta adreslerini gizler.</summary>
        public static string Redact(string text, Identity identity)
        {
            if (identity.ProfilePath.Length > 0)
            {
                // Günlüklerde yol üç biçimde geçebilir: C:\a, C:/a ve C:\\a
                foreach (string form in new[]
                         {
                             identity.ProfilePath.Replace(@"\", @"\\"),
                             identity.ProfilePath,
                             identity.ProfilePath.Replace('\\', '/')
                         })
                {
                    text = text.Replace(form, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
                }
            }

            // Başka bir hesabın klasörü.
            text = Regex.Replace(text, @"([a-z]:[\\/]+Users[\\/]+)[^\\/\r\n""']+", "$1<kullanıcı>",
                RegexOptions.IgnoreCase);

            text = Regex.Replace(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "<e-posta>");
            text = Word(text, identity.UserName, "<kullanıcı>");
            return Word(text, identity.MachineName, "<bilgisayar>");
        }

        private static string Word(string text, string word, string replacement) =>
            word.Length < 3
                ? text
                : Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])",
                    replacement, RegexOptions.IgnoreCase);
    }
}
