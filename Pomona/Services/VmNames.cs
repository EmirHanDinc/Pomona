using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pomona.Services
{
    public static class VmNames
    {
        // reims-ctl kuralı: 1-64 harf, rakam, '-', '_' veya '.'; '-' ve '.' ile başlayamaz.
        private static readonly Regex Pattern =
            new(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,63}\z");

        public static bool IsValid(string name) => Pattern.IsMatch(name);

        // Linux ve Windows makineleri reims-ctl'e gitmez; adda boşluk olabilir. Başta ve sonda boşluk,
        // sonda nokta ve Windows'un aygıt adları (CON, NUL…) klasör adı olarak kullanılamaz.
        private static readonly Regex GuestPattern =
            new(@"^[A-Za-z0-9_][A-Za-z0-9_.\- ]{0,63}\z");

        private static readonly Regex DeviceName =
            new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\..*)?\z", RegexOptions.IgnoreCase);

        public static bool IsValidGuest(string name) =>
            GuestPattern.IsMatch(name) && !name.EndsWith(' ') && !name.EndsWith('.') &&
            !DeviceName.IsMatch(name.Trim());

        /// <summary>Yeni makine adı için ilk sorun; yoksa null.</summary>
        public static string? Problem(
            string name, IEnumerable<string> existingNames, string targetFolder, bool guest = false)
        {
            if (name.Length == 0)
                return L.T("Makine adını yazın.");

            if (guest ? !IsValidGuest(name) : !IsValid(name))
                return guest
                    ? L.T("Ad en fazla 64 karakter olmalı; yalnızca İngilizce harf, rakam, boşluk, '-', '_' ve '.' içerebilir. '-', '.' veya boşlukla başlayamaz; boşluk veya '.' ile bitemez.")
                    : L.T("Ad en fazla 64 karakter olmalı; yalnızca İngilizce harf, rakam, '-', '_' ve '.' içerebilir, '-' veya '.' ile başlayamaz.");

            if (name.Contains("backup", StringComparison.OrdinalIgnoreCase))
                return L.T("Adında \"backup\" geçen klasörler taramada gizlenir; başka bir ad seçin.");

            if (existingNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                Directory.Exists(targetFolder) || File.Exists(targetFolder))
            {
                return L.T("Bu adda bir makine veya klasör zaten var.");
            }

            return null;
        }
    }
}
