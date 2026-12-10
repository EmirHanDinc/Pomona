using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pomona.Services;
using Pomona.ViewModels;

namespace Pomona.Views
{
    /// <summary>
    /// Çalışan makinenin penceresinin üstünde duran denetim çubuğu. Pencereyi izler; makine
    /// penceresi kapanınca kendisi de kapanır. Düğmeler ana ekrandaki komutları çalıştırır.
    /// </summary>
    public partial class EmulatorBar : Window
    {
        private readonly MainViewModel viewModel;
        private readonly string folder;
        private readonly nint target;
        private readonly long originalStyle;
        private readonly Action showPomona;
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

        // Alan olarak tutulur: Windows çağırırken çöp toplayıcı silmesin.
        private readonly EmulatorWindow.WinEvent moved;
        private readonly EmulatorWindow.WinEvent focused;
        private nint moveHook;
        private nint focusHook;
        private nint handle;
        private (int X, int Y, ScreenRect Window)? drag;

        // Tam ekran: çubuk gizlidir, imleç üste gelince çıkar.
        private readonly DispatcherTimer pointer = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private ScreenRect? windowed;
        private bool revealed;
        private int dwell;

        /// <summary>Makine penceresi kapandı (Pomona kapanırken değil).</summary>
        public event Action<string>? WindowGone;

        public EmulatorBar(MainViewModel viewModel, string folder, nint target, int pid, Action showPomona)
        {
            InitializeComponent();
            this.viewModel = viewModel;
            this.folder = folder;
            this.target = target;
            this.showPomona = showPomona;

            moved = (_, _, window, objectId, _, _, _) =>
            {
                if (window == target && objectId == 0)
                    Follow();
            };
            focused = (_, _, _, _, _, _, _) => Stack();

            originalStyle = EmulatorWindow.RemoveCaption(target);
            EmulatorWindow.SetAppId(target, EmulatorWindow.AppId);
            EmulatorWindow.SetRoundCorners(target, false);

            handle = new WindowInteropHelper(this).EnsureHandle();
            EmulatorWindow.MakeToolbar(handle);

            Show();
            Fit();

            // Yer değiştirme ve küçültme olayları yalnızca makine sürecinden, odak her yerden.
            moveHook = EmulatorWindow.Hook(0x800B, 0x800B, moved, pid);
            focusHook = EmulatorWindow.Hook(0x0003, 0x0017, focused);

            pointer.Tick += (_, _) => WatchPointer();
            timer.Tick += (_, _) => Refresh();
            timer.Start();
            Refresh();
        }

        private VirtualMachineViewModel? Machine =>
            viewModel.Machines.FirstOrDefault(m => m.FolderPath.Equals(folder, StringComparison.OrdinalIgnoreCase));

        private bool IsFullScreen => windowed != null;

        private double Scale =>
            PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M22 ?? 1;

        private int BarPixels => (int)Math.Ceiling(Height * Scale);

        // Tam ekranda ekranın üst ortasında duran kısa çubuk.
        private ScreenRect Floating()
        {
            ScreenRect screen = EmulatorWindow.Screen(target);
            int width = Math.Min(screen.Width, (int)(440 * Scale));

            return new ScreenRect(screen.Left + (screen.Width - width) / 2, screen.Top, width, BarPixels);
        }

        private void Fit()
        {
            ScreenRect window = EmulatorWindow.VisibleBounds(target);
            ScreenRect fitted = EmulatorWindow.Fit(window, EmulatorWindow.WorkArea(target), BarPixels);

            if (fitted != window)
                EmulatorWindow.MoveVisible(target, fitted);

            Follow();
        }

        private void Follow()
        {
            if (!EmulatorWindow.Exists(target))
                return;

            if (EmulatorWindow.IsMinimized(target))
            {
                Visibility = Visibility.Hidden;
                return;
            }

            if (IsFullScreen)
            {
                Visibility = revealed ? Visibility.Visible : Visibility.Hidden;
                EmulatorWindow.Place(handle, Floating());
                return;
            }

            Visibility = Visibility.Visible;

            ScreenRect window = EmulatorWindow.VisibleBounds(target);
            ScreenRect work = EmulatorWindow.WorkArea(target);
            int bar = BarPixels;

            // Üstte yer yoksa çubuk pencerenin üst kenarının üzerinde durur.
            EmulatorWindow.Place(handle,
                new ScreenRect(window.Left, Math.Max(work.Top, window.Top - bar), window.Width, bar));
        }

        private void Stack()
        {
            if (!EmulatorWindow.Exists(target) || EmulatorWindow.IsMinimized(target))
            {
                Follow();
                return;
            }

            nint front = EmulatorWindow.Foreground();
            Follow();
            EmulatorWindow.StackAbove(handle, target, front == target || front == handle);
        }

        private void Refresh()
        {
            if (!EmulatorWindow.Exists(target))
            {
                Close();
                WindowGone?.Invoke(folder);
                return;
            }

            // Makine penceresi başlığını geri koyarsa yeniden kaldırılır.
            if (EmulatorWindow.HasCaption(target))
            {
                EmulatorWindow.RemoveCaption(target);

                if (!IsFullScreen)
                    Fit();
            }

            // Çözünürlük değişince pencere kendini yeniden boyutlandırabilir.
            if (IsFullScreen && !EmulatorWindow.IsMinimized(target) &&
                (EmulatorWindow.HasResizeFrame(target) ||
                 EmulatorWindow.Bounds(target) != EmulatorWindow.Screen(target)))
            {
                Cover();
            }

            VirtualMachineViewModel? machine = Machine;

            // Çalışırken yalnızca ad ve yeşil nokta; bir işlem sürerken ne yapıldığı da yazılır.
            Caption.Text = machine == null ? ""
                : machine.OperationText is { } doing ? machine.Name + "  ·  " + doing : machine.Name;
            Dot.Fill = machine?.OperationText == null ? Running : Busy;
            Shutdown.IsEnabled = Restart.IsEnabled = machine?.CanStop == true;
            ForceStop.IsEnabled = machine?.CanForceStop == true;
        }

        private static readonly Brush Running = new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x8C));
        private static readonly Brush Busy = new SolidColorBrush(Color.FromRgb(0xF2, 0xB8, 0x4B));

        private void WatchPointer()
        {
            nint front = EmulatorWindow.Foreground();
            (int x, int y) = EmulatorWindow.Cursor();

            bool wanted = (front == target || front == handle) &&
                EmulatorWindow.Reveal(revealed, x, y, EmulatorWindow.Screen(target), Floating());

            // Üst kenardan geçip giden imleç çubuğu açmasın.
            dwell = wanted && !revealed ? dwell + 1 : 0;
            bool show = wanted && (revealed || dwell >= 3);

            if (show != revealed)
            {
                revealed = show;
                Follow();

                if (show)
                    EmulatorWindow.StackAbove(handle, target, front: true);
            }
        }

        private void Cover()
        {
            EmulatorWindow.SetResizeFrame(target, false);
            EmulatorWindow.Place(target, EmulatorWindow.Screen(target));
        }

        private void SetFullScreen(bool full)
        {
            if (full == IsFullScreen)
                return;

            if (full)
            {
                windowed = EmulatorWindow.Bounds(target);
                Cover();
                pointer.Start();
            }
            else
            {
                ScreenRect back = windowed!.Value;
                windowed = null;
                pointer.Stop();
                EmulatorWindow.SetResizeFrame(target, true);
                // Dış sınırlar saklandığı için pencere eski boyutuna birebir döner.
                EmulatorWindow.Place(target, back);
            }

            revealed = false;
            dwell = 0;
            FullScreen.Content = full ? "\uE73F" : "\uE740";
            FullScreen.ToolTip = full ? L.T("Tam ekrandan çık") : L.T("Tam ekran");
            Surface.CornerRadius = full ? new CornerRadius(0, 0, 12, 12) : new CornerRadius(9, 9, 0, 0);
            Follow();
        }

        private void Run(ICommand command)
        {
            if (Machine is { } machine && command.CanExecute(machine))
                command.Execute(machine);
        }

        private void OnShutdown(object sender, RoutedEventArgs e) => Run(viewModel.ShutdownCommand);
        private void OnRestart(object sender, RoutedEventArgs e) => Run(viewModel.RestartCommand);
        private void OnForceStop(object sender, RoutedEventArgs e) => Run(viewModel.ForceStopCommand);
        private void OnMinimize(object sender, RoutedEventArgs e) => EmulatorWindow.Minimize(target);
        private void OnShowPomona(object sender, RoutedEventArgs e) => showPomona();

        private void OnFullScreen(object sender, RoutedEventArgs e) => SetFullScreen(!IsFullScreen);

        // Başlık çubuğu olmadığı için pencere buradan sürüklenir.
        private void OnDragStart(object sender, MouseButtonEventArgs e)
        {
            if (IsFullScreen)
                return;

            (int x, int y) = EmulatorWindow.Cursor();
            drag = (x, y, EmulatorWindow.VisibleBounds(target));
            ((UIElement)sender).CaptureMouse();
        }

        private void OnDrag(object sender, MouseEventArgs e)
        {
            if (drag is not { } start)
                return;

            (int x, int y) = EmulatorWindow.Cursor();
            EmulatorWindow.MoveVisible(target, start.Window with
            {
                Left = start.Window.Left + x - start.X,
                Top = start.Window.Top + y - start.Y
            });
        }

        private void OnDragEnd(object sender, MouseButtonEventArgs e)
        {
            drag = null;
            ((UIElement)sender).ReleaseMouseCapture();
        }

        protected override void OnClosed(EventArgs e)
        {
            timer.Stop();
            pointer.Stop();
            EmulatorWindow.Unhook(moveHook);
            EmulatorWindow.Unhook(focusHook);

            // Pomona kapanırken pencere eski hâline döner.
            if (EmulatorWindow.Exists(target))
            {
                SetFullScreen(false);
                EmulatorWindow.SetRoundCorners(target, true);
                EmulatorWindow.RestoreStyle(target, originalStyle);
                EmulatorWindow.SetAppId(target, null);
            }

            base.OnClosed(e);
        }
    }
}
