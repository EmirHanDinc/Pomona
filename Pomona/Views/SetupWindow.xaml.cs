using Pomona.Services;
using System.Windows;
using Pomona.ViewModels;

namespace Pomona.Views
{
    public partial class SetupWindow : Window
    {
        public SetupWindow()
        {
            InitializeComponent();
            Services.TitleBar.Match(this);

            Closing += (_, e) =>
            {
                if (DataContext is not SetupViewModel { IsRunning: true } viewModel)
                    return;

                MessageBox.Show(this, L.T("Kurulum sürüyor. Bitmesini bekleyin veya iptal edin."),
                    "Pomona", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Cancel = true;
            };
        }
    }
}
