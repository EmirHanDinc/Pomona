using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Pomona.Services
{
    /// <summary>Makineyi Pomona üzerinden başlatan masaüstü kısayolu.</summary>
    public static class DesktopShortcut
    {
        public const string Argument = "--start";

        /// <returns>Oluşturulan .lnk dosyasının yolu.</returns>
        public static string Create(string desktop, string name, string machineFolder, string program)
        {
            string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            string file = Path.Combine(desktop, safe + " (Pomona).lnk");

            Type type = Type.GetTypeFromProgID("WScript.Shell")
                ?? throw new InvalidOperationException(L.T("Windows kısayol bileşeni bulunamadı."));
            dynamic shell = Activator.CreateInstance(type)!;

            try
            {
                dynamic link = shell.CreateShortcut(file);
                link.TargetPath = program;
                link.Arguments = $"{Argument} \"{machineFolder.TrimEnd('\\')}\"";
                link.WorkingDirectory = Path.GetDirectoryName(program);
                link.IconLocation = program + ",0";
                link.Save();
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }

            return file;
        }

        /// <summary>Komut satırında istenen makine klasörü; yoksa null.</summary>
        public static string? Requested(string[] arguments)
        {
            int index = Array.IndexOf(arguments, Argument);

            return index >= 0 && index + 1 < arguments.Length && arguments[index + 1].Length > 0
                ? arguments[index + 1]
                : null;
        }
    }
}
