using System.Windows.Controls;

namespace Pomona.Views
{
    public partial class DetailsView : UserControl
    {
        public DetailsView() => InitializeComponent();

        // Günlüğün en yeni satırları sondadır.
        private void LogChanged(object sender, TextChangedEventArgs e) =>
            ((TextBox)sender).ScrollToEnd();
    }
}
