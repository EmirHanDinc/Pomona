using System.Windows.Controls;
using System.Windows.Input;

namespace VMManager.Views
{
    public partial class MachineCard : UserControl
    {
        public MachineCard() => InitializeComponent();

        private void Actions_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            e.Handled = true;
    }
}
