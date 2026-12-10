using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Pomona.Services;

namespace Pomona.Views
{
    public enum PromptKind { Information, Question, Warning, Error }

    /// <summary>
    /// Windows'un ileti kutusu yerine programın temasındaki onay ve uyarı penceresi.
    /// Onay sorularında varsayılan düğme "Hayır"dır: yanlışlıkla Enter'a basmak işlem başlatmaz.
    /// </summary>
    public partial class PromptWindow : Window
    {
        private readonly string message;

        public PromptWindow(string message, PromptKind kind, bool question, string? details = null)
        {
            InitializeComponent();
            this.message = string.IsNullOrEmpty(details) ? message : message + "\n\n" + details;

            if (!string.IsNullOrEmpty(details))
            {
                Details.Text = details;
                More.Content = L.T("Ayrıntılar");
                More.Visibility = Visibility.Visible;
            }

            (string heading, string body) = Split(message);
            Heading.Text = heading;
            Body.Text = body;
            Heading.Visibility = heading.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Body.Visibility = body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            (string glyph, string brush) = kind switch
            {
                PromptKind.Warning => ("", "Warning"),
                PromptKind.Error => ("", "Danger"),
                PromptKind.Question => ("", "AccentSoft"),
                _ => ("", "AccentSoft")
            };
            Glyph.Text = glyph;
            Glyph.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brush);

            if (question)
            {
                Yes.Content = L.T("Evet");
                No.Content = L.T("Hayır");
                No.IsDefault = true;
                Loaded += (_, _) => No.Focus();
            }
            else
            {
                No.Visibility = Visibility.Collapsed;
                No.IsCancel = false;
                Yes.Content = L.T("Tamam");
                Yes.IsDefault = Yes.IsCancel = true;
                Loaded += (_, _) => Yes.Focus();
            }

            // İleti kutusundaki gibi Ctrl+C metnin tamamını kopyalar.
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => Copy()));
        }

        /// <summary>Boş satırdan önceki kısa ilk paragraf başlık olur.</summary>
        public static (string Heading, string Body) Split(string message)
        {
            string text = message.Replace("\r\n", "\n").Trim();
            int gap = text.IndexOf("\n\n", StringComparison.Ordinal);

            if (gap < 0)
                return text.Length <= 140 ? (text, "") : ("", text);

            return gap <= 140 ? (text[..gap].Trim(), text[gap..].Trim()) : ("", text);
        }

        /// <summary>"Evet" seçilirse true.</summary>
        public static bool Ask(Window? owner, string message, PromptKind kind = PromptKind.Warning) =>
            Create(owner, message, kind, question: true).ShowDialog() == true;

        public static void Tell(
            Window? owner, string message, PromptKind kind = PromptKind.Information, string? details = null) =>
            Create(owner, message, kind, question: false, details).ShowDialog();

        private static PromptWindow Create(
            Window? owner, string message, PromptKind kind, bool question, string? details = null)
        {
            var window = new PromptWindow(message, kind, question, details);

            if (owner is { IsLoaded: true, IsVisible: true })
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                window.ShowInTaskbar = true;
            }

            return window;
        }

        private void Copy()
        {
            try
            {
                Clipboard.SetText(message);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Pano başka bir programda açık olabilir.
            }
        }

        private void OnMore(object sender, RoutedEventArgs e) =>
            Details.Visibility = Details.IsVisible ? Visibility.Collapsed : Visibility.Visible;

        private void OnYes(object sender, RoutedEventArgs e) => DialogResult = true;
        private void OnNo(object sender, RoutedEventArgs e) => DialogResult = false;

        private void OnDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }
    }
}
