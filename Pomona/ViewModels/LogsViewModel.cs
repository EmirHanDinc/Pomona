using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Pomona.Services;

namespace Pomona.ViewModels
{
    /// <summary>Hata raporu için dış bağımlılıklar.</summary>
    public sealed record ReportOptions(Func<string, string?> PickFile, Func<Task<HostSpecs>> Probe, Action<string> Show);

    /// <summary>Path boşsa uygulama günlüğü, doluysa bir makinenin günlük dosyası.</summary>
    public sealed record LogSource(string Title, string? Path)
    {
        public override string ToString() => Title;
    }

    /// <summary>Uygulama ve sanal makine günlükleri; seviye ve metne göre süzülür.</summary>
    public class LogsViewModel : ViewModelBase
    {
        private static readonly LogSource Application = new(L.T("Uygulama"), null);

        private readonly AppLog log;
        private readonly Func<IEnumerable<VirtualMachineViewModel>> machines;
        private readonly Action<string> showWarning;

        private IReadOnlyList<LogSource> sources = new[] { Application };
        private LogSource selectedSource = Application;
        private string level = L.T("Tümü");
        private string search = "";
        private IReadOnlyList<LogEntry> entries = Array.Empty<LogEntry>();
        private string summary = "";
        private readonly ReportOptions? report;
        private bool reporting;

        public LogsViewModel(
            AppLog log,
            Func<IEnumerable<VirtualMachineViewModel>> machines,
            Action<string> showWarning,
            ReportOptions? report = null)
        {
            this.report = report;
            this.log = log;
            this.machines = machines;
            this.showWarning = showWarning;

            RefreshCommand = new RelayCommand(_ => Refresh());
            OpenFolderCommand = new RelayCommand(_ => OpenFolder(), _ => FolderPath != null);

            ReportCommand = new RelayCommand(async _ => await ReportAsync(), _ => report != null && !reporting);

            // Yeni kayıt arka plan iş parçacığından da gelebilir.
            SynchronizationContext? ui = SynchronizationContext.Current;

            log.Added += (_, _) =>
            {
                if (selectedSource.Path != null)
                    return;

                if (ui == null || ui == SynchronizationContext.Current)
                    Apply();
                else
                    ui.Post(_ => Apply(), null);
            };

            Apply();
        }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand OpenFolderCommand { get; }
        public RelayCommand ReportCommand { get; }

        public string[] Levels { get; } = { L.T("Tümü"), L.T("Bilgi"), L.T("Uyarı"), L.T("Hata") };

        public IReadOnlyList<LogSource> Sources
        {
            get => sources;
            private set => Set(ref sources, value);
        }

        public LogSource SelectedSource
        {
            get => selectedSource;
            set
            {
                // Liste yenilenirken ComboBox geçici olarak null atar.
                if (value != null && Set(ref selectedSource, value))
                    Apply();
            }
        }

        public string Level
        {
            get => level;
            set
            {
                if (value != null && Set(ref level, value))
                    Apply();
            }
        }

        public string Search
        {
            get => search;
            set
            {
                if (Set(ref search, value))
                    Apply();
            }
        }

        /// <summary>Süzülmüş kayıtlar, en yenisi üstte.</summary>
        public IReadOnlyList<LogEntry> Entries
        {
            get => entries;
            private set => Set(ref entries, value);
        }

        public string Summary
        {
            get => summary;
            private set => Set(ref summary, value);
        }

        private string? FolderPath =>
            Path.GetDirectoryName(selectedSource.Path ?? log.FilePath);

        /// <summary>Sayfa açıldığında: makine günlükleri listesi ve kayıtlar yenilenir.</summary>
        public void Refresh()
        {
            var found = new List<LogSource> { Application };

            foreach (VirtualMachineViewModel machine in machines())
            {
                try
                {
                    var directory = new DirectoryInfo(Path.Combine(machine.FolderPath, "logs"));

                    if (directory.Exists)
                    {
                        found.AddRange(directory.GetFiles("*.log")
                            .OrderByDescending(f => f.LastWriteTimeUtc)
                            .Select(f => new LogSource($"{machine.Name} · {f.Name}", f.FullName)));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Warn(machine.Name, L.T("Günlük klasörü okunamadı: ") + ex.Message);
                }
            }

            LogSource keep = found.FirstOrDefault(s => s.Path == selectedSource.Path) ?? Application;

            Sources = found;
            selectedSource = keep;
            OnPropertyChanged(nameof(SelectedSource));
            Apply();
        }

        private void Apply()
        {
            IEnumerable<LogEntry> all;
            string error = "";

            try
            {
                all = selectedSource.Path is string path
                    ? AppLog.ReadMachineLog(path, selectedSource.Title)
                    : log.Entries;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                all = Array.Empty<LogEntry>();
                error = L.T("Günlük okunamadı: ") + ex.Message;
            }

            Entries = all
                .Where(e => Level == L.T("Tümü") || e.LevelText == Level)
                .Where(e => Search.Length == 0 ||
                            e.Message.Contains(Search, StringComparison.CurrentCultureIgnoreCase) ||
                            e.Source.Contains(Search, StringComparison.CurrentCultureIgnoreCase))
                .Reverse()
                .ToList();

            Summary = error.Length > 0 ? error
                : Entries.Count == 0 ? L.T("Eşleşen kayıt yok.")
                : L.F("{0} kayıt", Entries.Count);
        }

        /// <summary>Hata kaydına eklenecek dosyayı kullanıcının seçtiği yere yazar.</summary>
        public async Task ReportAsync()
        {
            const string name = "pomona-hata-raporu.txt";

            if (report == null || reporting || report.PickFile(name) is not string target)
                return;

            reporting = true;

            try
            {
                var hardware = new List<string>();

                try
                {
                    hardware.AddRange(HostAdvisor.Assess(await report.Probe()).Findings
                        .Select(f => $"{f.Title}: {f.Value}"));
                }
                catch (Exception ex)
                {
                    // Donanım okunamasa da günlükler rapora girer.
                    hardware.Add(L.T("Donanım okunamadı: ") + ex.Message);
                }

                Refresh();

                var logs = new List<(string, IEnumerable<LogEntry>)>();

                // Seri konsol günlükleri konuk sisteme aittir; rapora girmez.
                foreach (LogSource source in Sources.Where(s => s.Path != null &&
                             !Path.GetFileName(s.Path).Contains("serial", StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        logs.Add((source.Title, AppLog.ReadMachineLog(source.Path!, source.Title)));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logs.Add((source.Title, new[] { new LogEntry(null, LogLevel.Warning, source.Title, L.T("Okunamadı: ") + ex.Message) }));
                    }
                }

                File.WriteAllText(target, ErrorReport.Build(
                    typeof(LogsViewModel).Assembly.GetName().Version?.ToString(3) ?? "?",
                    Environment.OSVersion.Version.ToString(),
                    hardware, log.Entries, logs, Identity.Current));

                report.Show(L.T("Rapor hazır:\n") + target +
                            L.T("\n\nHiçbir yere gönderilmedi. Paylaşmadan önce dosyaya bir göz atın."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                showWarning(L.T("Rapor yazılamadı:\n") + ex.Message);
            }
            finally
            {
                reporting = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        private void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(FolderPath!);
                Process.Start(new ProcessStartInfo(FolderPath!) { UseShellExecute = true });
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                showWarning(L.T("Klasör açılamadı:\n") + ex.Message);
            }
        }
    }
}
