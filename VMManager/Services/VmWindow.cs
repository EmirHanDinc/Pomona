using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace VMManager.Services
{
    /// <summary>
    /// Sanal makinenin penceresi ekran dışına itilmiş mi? Pencereye dokunmaz, yalnızca okur.
    /// </summary>
    public static class VmWindow
    {
        // Pencerenin açılıp yerleşmesi birkaç saniye sürer.
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(7);

        /// <summary>Sorun varsa kullanıcıya gösterilecek açıklama, yoksa null.</summary>
        public static async Task<string?> CheckAsync(int qemuPid)
        {
            await Task.Delay(Settle);

            if (!IsOffScreen(qemuPid))
                return null;

            // WSM kendi arka plan hizmeti çalışırken makine pencerelerini gizleyebiliyor.
            bool wsm = Process.GetProcessesByName("wsmd").Length > 0;

            return "Makine çalışıyor ama penceresi ekranın dışında tutuluyor." +
                   (wsm
                       ? "\n\nBüyük olasılıkla WSM yapıyor: saatin yanındaki simgesinden WSM'den " +
                         "tamamen çıkın, sonra makineyi kapatıp yeniden başlatın."
                       : "\n\nPencereyi taşıyan başka bir program olabilir.");
        }

        /// <summary>Simge durumuna küçültülmüş pencere bu sayılmaz.</summary>
        public static bool IsOffScreen(int qemuPid)
        {
            bool offScreen = false;
            var title = new StringBuilder(64);

            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint pid);

                if (pid != qemuPid || !IsWindowVisible(window) || IsIconic(window))
                    return true;

                title.Clear();
                GetWindowText(window, title, title.Capacity);

                if (title.ToString().StartsWith("Reims", StringComparison.Ordinal) &&
                    GetWindowRect(window, out Rect rect) && rect.Left <= -30000)
                {
                    offScreen = true;
                }

                return true;
            }, IntPtr.Zero);

            return offScreen;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        private delegate bool WindowCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
    }
}
