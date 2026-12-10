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

                PromptWindow.Tell(this, L.T("Kurulum sürüyor. Bitmesini bekleyin veya iptal edin."),
                    PromptKind.Warning);
                e.Cancel = true;
            };
        }
    }
}
