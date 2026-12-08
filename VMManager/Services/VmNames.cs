using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VMManager.Services
{
    public static class VmNames
    {
        // reims-ctl kuralı: 1-64 harf, rakam, '-', '_' veya '.'; '-' ve '.' ile başlayamaz.
        private static readonly Regex Pattern =
            new(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,63}\z");

        public static bool IsValid(string name) => Pattern.IsMatch(name);

        /// <summary>Yeni makine adı için ilk sorun; yoksa null.</summary>
        public static string? Problem(
            string name, IEnumerable<string> existingNames, string targetFolder)
        {
            if (name.Length == 0)
                return "Makine adını yazın.";

            if (!IsValid(name))
                return "Ad en fazla 64 karakter olmalı; yalnızca İngilizce harf, rakam, " +
                       "'-', '_' ve '.' içerebilir, '-' veya '.' ile başlayamaz.";

            if (name.Contains("backup", StringComparison.OrdinalIgnoreCase))
                return "Adında \"backup\" geçen klasörler taramada gizlenir; başka bir ad seçin.";

            if (existingNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                Directory.Exists(targetFolder) || File.Exists(targetFolder))
            {
                return "Bu adda bir makine veya klasör zaten var.";
            }

            return null;
        }
    }
}
