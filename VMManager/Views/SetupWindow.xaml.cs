using System.Windows;
using VMManager.ViewModels;

namespace VMManager.Views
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

                MessageBox.Show(this, "Kurulum sürüyor. Bitmesini bekleyin veya iptal edin.",
                    "VM Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Cancel = true;
            };
        }
    }
}
