using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Pomona.Services
{
    /// <summary>Boş yol "otomatik bul / varsayılan" demektir.</summary>
    public sealed record AppSettings
    {
        public string ReimsCtlPath { get; init; } = "";
        public string QemuPath { get; init; } = "";
        public string VmFolder { get; init; } = "";
        public bool LightTheme { get; init; }
        public bool ScanOnStartup { get; init; } = true;
        public int RescanMinutes { get; init; }
        /// <summary>Kullanıcı uyumluluk sonucunu görüp kuruluma devam etti.</summary>
        public bool CompatibilityAccepted { get; init; }
        public bool CheckForUpdates { get; init; } = true;
        /// <summary>Makine çalışırken Windows kapanışını bekletir ve uykuyu engeller.</summary>
        public bool ProtectRunning { get; init; } = true;
        /// <summary>Makine başlayınca Pomona küçülür, makine penceresine denetim çubuğu eklenir.</summary>
        public bool EmulatorControls { get; init; } = true;
        /// <summary>Pencere kapatılınca program bildirim alanında kalır.</summary>
        public bool CloseToTray { get; init; }
        /// <summary>Kaç günde bir otomatik yedek alınacağı; 0 kapalı.</summary>
        public int AutoBackupDays { get; init; }
        public string AutoBackupFolder { get; init; } = "";
        /// <summary>"tr", "en" veya boş (Windows dili).</summary>
        public string Language { get; init; } = "";
    }

    /// <summary>settings.json. Dosya yolu yoksa ayarlar yalnızca bellekte tutulur.</summary>
    public class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        private readonly string? file;

        public SettingsStore(string? file = null) => this.file = file;

        public AppSettings Current { get; private set; } = new();

        /// <summary>Dosya okunamadıysa açıklaması; varsayılanlarla devam edilir.</summary>
        public string? LoadError { get; private set; }

        public SettingsStore Load()
        {
            try
            {
                if (file != null && File.Exists(file))
                    Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                LoadError = L.T("Ayar dosyası okunamadı, varsayılanlar kullanılıyor: ") + ex.Message;
            }

            return this;
        }

        public void Save(AppSettings settings)
        {
            if (file != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);

                // Yarım yazılmış bir dosya kalmasın.
                File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(settings, Options));
                File.Move(file + ".tmp", file, overwrite: true);
            }

            Current = settings;
        }
    }

    public interface IStartupRegistration
    {
        bool IsEnabled { get; }
        void Set(bool enabled);
    }

    /// <summary>Windows açılışında başlatma: yalnızca geçerli kullanıcının Run anahtarı.</summary>
    public class RegistryStartup : IStartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Pomona";
        private const string PreviousValueName = "VMManager";

        public bool IsEnabled
        {
            get
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) != null || key?.GetValue(PreviousValueName) != null;
            }
        }

        public void Set(bool enabled)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            key.DeleteValue(PreviousValueName, throwOnMissingValue: false);

            if (enabled)
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        /// <summary>Eski adla yazılmış kayıt artık var olmayan programı gösteriyorsa yenilenir.</summary>
        public void MigratePrevious()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);

            if (key?.GetValue(PreviousValueName) is string command && !File.Exists(command.Trim('"')))
                Set(true);
        }
    }
}
