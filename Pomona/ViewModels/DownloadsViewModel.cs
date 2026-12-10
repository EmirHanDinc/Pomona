using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Pomona.Services;

namespace Pomona.ViewModels
{
    public sealed record DownloadedImage(string Path, string Name, string Detail, RelayCommand Delete);

    /// <summary>İndirilmiş macOS imajları (yarım kalanlar dahil) ve silinmeleri.</summary>
    public class DownloadsViewModel : ViewModelBase
    {
        private readonly IReadOnlyList<string> folders;
        private readonly Func<IEnumerable<VirtualMachineViewModel>> machines;
        private readonly Func<bool> busy;
        private readonly Func<string, bool> confirm;
        private readonly Action<string> showWarning;
        private readonly AppLog log;
        private string summary = "";

        public DownloadsViewModel(
            IReadOnlyList<string> folders, Func<IEnumerable<VirtualMachineViewModel>> machines,
            Func<bool> busy, Func<string, bool> confirm, Action<string> showWarning, AppLog log)
        {
            this.folders = folders;
            this.machines = machines;
            this.busy = busy;
            this.confirm = confirm;
            this.showWarning = showWarning;
            this.log = log;
        }

        public ObservableCollection<DownloadedImage> Items { get; } = new();

        public string Summary
        {
            get => summary;
            private set => Set(ref summary, value);
        }

        public void Refresh()
        {
            Items.Clear();
            long total = 0;

            foreach (string folder in folders)
            {
                FileInfo[] files;

                try
                {
                    var directory = new DirectoryInfo(folder);

                    if (!directory.Exists)
                        continue;

                    files = directory.GetFiles();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (FileInfo file in files.Where(f => IsImage(f.Name)).OrderBy(f => f.Name))
                {
                    string path = file.FullName;
                    string detail = Size(file.Length);

                    if (file.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                        detail += " · " + L.T("yarım kalmış indirme");

                    if (UsedBy(path) is string user)
                        detail += " · " + L.F("\"{0}\" makinesinde takılı", user);

                    total += file.Length;
                    Items.Add(new DownloadedImage(path, file.Name, detail, new RelayCommand(_ => Delete(path))));
                }
            }

            Summary = Items.Count == 0
                ? L.T("İndirilmiş imaj yok.")
                : L.F("Toplam {0}", Size(total));
        }

        public void Delete(string path)
        {
            if (busy())
            {
                showWarning(L.T("Makine oluşturma sürerken indirilen dosyalar silinmez."));
                return;
            }

            if (UsedBy(path) is string user)
            {
                showWarning(L.F("Bu imaj \"{0}\" makinesinde takılı; silinmedi. Önce Yönetim sekmesinden installer'ı çıkarın.", user));
                return;
            }

            if (!File.Exists(path))
            {
                Refresh();
                return;
            }

            if (!confirm(L.F("Bu dosya KALICI OLARAK silinsin mi?\n\n{0}\n\n{1}\n\nPomona'nın listelemediği bir makine bunu kullanıyor olabilir. Gerekirse yeniden indirmeniz gerekir.", path, Size(new FileInfo(path).Length))))
                return;

            try
            {
                File.Delete(path);
                log.Info(L.T("İndirmeler"), L.T("Silindi: ") + path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                showWarning(L.T("Dosya silinemedi; başka bir program kullanıyor olabilir.\n") + ex.Message);
            }

            Refresh();
        }

        private static bool IsImage(string name)
        {
            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                name = name[..^5];

            return name.EndsWith(".img", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase);
        }

        private static string Size(long bytes) => bytes >= 1L << 30
            ? $"{bytes / (double)(1L << 30):0.#} GB"
            : $"{bytes / (double)(1L << 20):0.#} MB";

        private string? UsedBy(string path) =>
            machines().FirstOrDefault(machine =>
                machine.Model.Installer.Length > 0 &&
                System.IO.Path.GetFullPath(machine.Model.Installer, machine.FolderPath)
                    .Equals(path, StringComparison.OrdinalIgnoreCase))?.Name;
    }
}
