using System.Windows.Controls;

namespace VMManager.Views
{
    public partial class DetailsView : UserControl
    {
        public DetailsView() => InitializeComponent();

        // Günlüğün en yeni satırları sondadır.
        private void LogChanged(object sender, TextChangedEventArgs e) =>
            ((TextBox)sender).ScrollToEnd();
    }
}
