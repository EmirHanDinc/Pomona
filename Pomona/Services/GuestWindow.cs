using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Pomona.Services
{
    /// <summary>
    /// Linux ve Windows konuklarının QEMU penceresine kendi görünümünü verir: işletim sistemine özel simge,
    /// "Ad — Sistem" başlığı, koyu ve renkli başlık çubuğu (Windows 11) ve makineye özel görev çubuğu
    /// kimliği. Böylece pencereler QEMU simgesiyle açılmaz, aynı qemu-system dosyasını kullanan başka
    /// programlarla (Android emülatörü gibi) görev çubuğunda birleşmez.
    /// </summary>
    public static class GuestWindow
    {
        public static string Title(GuestConfig config) => config.Name + " — " + SystemName(config.Os);

        public static string SystemName(GuestOs os) => os == GuestOs.Windows ? "Windows" : "Linux";

        /// <summary>Makineye özel görev çubuğu kimliği; adlar farklı olduğu için pencereler birleşmez.</summary>
        public static string AppId(string folder) =>
            "Pomona.Guest." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..12];

        /// <summary>Başlık çubuğu rengi, 0xRRGGBB.</summary>
        public static int Accent(GuestOs os) => os == GuestOs.Windows ? 0x0B4FA8 : 0x2A2F36;

        private static readonly Dictionary<(GuestOs, int), Icon> Icons = new();

        /// <summary>İşletim sistemine özel, kendi çizdiğimiz simge (Windows: mavi dört bölmeli, Linux: koyu uçbirim).</summary>
        public static Icon CreateIcon(GuestOs os, int size)
        {
            lock (Icons)
            {
                if (Icons.TryGetValue((os, size), out Icon? cached))
                    return cached;

                using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    float pad = size * 0.04f;
                    var box = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
                    float radius = size * 0.24f;

                    using var path = new GraphicsPath();
                    path.AddArc(box.Left, box.Top, radius, radius, 180, 90);
                    path.AddArc(box.Right - radius, box.Top, radius, radius, 270, 90);
                    path.AddArc(box.Right - radius, box.Bottom - radius, radius, radius, 0, 90);
                    path.AddArc(box.Left, box.Bottom - radius, radius, radius, 90, 90);
                    path.CloseFigure();

                    Color top = os == GuestOs.Windows ? Color.FromArgb(0x2D, 0x9B, 0xF0) : Color.FromArgb(0x3A, 0x40, 0x4A);
                    Color bottom = os == GuestOs.Windows ? Color.FromArgb(0x0B, 0x4F, 0xA8) : Color.FromArgb(0x16, 0x19, 0x1E);

                    using (var brush = new LinearGradientBrush(box, top, bottom, 90f))
                        g.FillPath(brush, path);

                    using var white = new SolidBrush(Color.White);

                    if (os == GuestOs.Windows)
                    {
                        float cell = size * 0.2f, gap = size * 0.04f, start = (size - 2 * cell - gap) / 2f;

                        for (int row = 0; row < 2; row++)
                            for (int column = 0; column < 2; column++)
                                g.FillRectangle(white, start + column * (cell + gap), start + row * (cell + gap), cell, cell);
                    }
                    else
                    {
                        using var font = new Font("Consolas", size * 0.34f, FontStyle.Bold, GraphicsUnit.Pixel);
                        using var amber = new SolidBrush(Color.FromArgb(0xFF, 0xB3, 0x3D));
                        var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(">_", font, amber, new RectangleF(0, size * 0.02f, size, size), format);
                    }
                }

                // GetHicon tutamağı program boyunca tutulur; yalnızca birkaç simge vardır.
                Icon icon = Icon.FromHandle(bitmap.GetHicon());
                Icons[(os, size)] = icon;
                return icon;
            }
        }

        /// <summary>
        /// Makine penceresi açılınca stilini uygular ve pencere yaşadıkça başlığı korur (QEMU başlığı kendisi
        /// yeniler). Süreç bitince veya iptal edilince döner.
        /// </summary>
        public static async Task StyleAsync(string folder, GuestConfig config, int pid, CancellationToken cancellation = default)
        {
            string title = Title(config);
            string appId = AppId(folder);
            nint styled = 0;

            while (!cancellation.IsCancellationRequested && IsAlive(pid))
            {
                nint window = FindWindow(pid);

                if (window != 0)
                {
                    if (window != styled)
                    {
                        Apply(window, config.Os, appId);
                        styled = window;
                    }

                    if (CurrentTitle(window) != title)
                        SetTitle(window, title);
                }

                try { await Task.Delay(window == 0 ? 500 : 1500, cancellation); }
                catch (OperationCanceledException) { return; }
            }
        }

        public static void Apply(nint window, GuestOs os, string appId)
        {
            SendTimeout(window, WmSetIcon, IconBig, CreateIcon(os, 48).Handle);
            SendTimeout(window, WmSetIcon, IconSmall, CreateIcon(os, 16).Handle);
            EmulatorWindow.SetAppId(window, appId);

            int dark = 1;
            int caption = ToColorRef(Accent(os));
            int text = ToColorRef(0xFFFFFF);
            int border = caption;
            DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(window, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(window, 36, ref text, sizeof(int));
            DwmSetWindowAttribute(window, 34, ref border, sizeof(int));
        }

        public static int ToColorRef(int rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);

        public static nint FindWindow(int pid)
        {
            nint found = 0;
            var title = new StringBuilder(128);
            var className = new StringBuilder(64);

            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint owner);

                if (owner != pid || !IsWindowVisible(window) || GetWindow(window, 4) != 0)
                    return true;

                className.Clear();
                GetClassName(window, className, className.Capacity);
                title.Clear();
                GetWindowText(window, title, title.Capacity);

                // QEMU'nun GTK penceresi; yardımcı pencereler (ipucu, menü) sayılmaz.
                if (className.ToString().Contains("gdkWindowToplevel", StringComparison.Ordinal) ||
                    title.ToString().Contains("QEMU", StringComparison.OrdinalIgnoreCase))
                {
                    found = window;
                    return false;
                }

                return true;
            }, 0);

            return found;
        }

        public static string CurrentTitle(nint window)
        {
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            return title.ToString();
        }

        public static void SetTitle(nint window, string title)
        {
            nint text = Marshal.StringToHGlobalUni(title);

            try { SendTimeout(window, WmSetText, 0, text); }
            finally { Marshal.FreeHGlobal(text); }
        }

        /// <summary>Pencerenin şu anki büyük simgesi (denemeler için); yoksa 0.</summary>
        public static nint BigIcon(nint window) => SendTimeout(window, WmGetIcon, IconBig, 0);

        private static bool IsAlive(int pid)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        // Yanıt vermeyen pencere Pomona'yı kilitlemesin diye zaman aşımlı gönderilir.
        private static nint SendTimeout(nint window, uint message, nint wParam, nint lParam)
        {
            SendMessageTimeout(window, message, wParam, lParam, 0x2, 1000, out nint result);
            return result;
        }

        private const uint WmSetText = 0x000C, WmGetIcon = 0x007F, WmSetIcon = 0x0080;
        private const nint IconSmall = 0, IconBig = 1;

        private delegate bool WindowCallback(nint window, nint parameter);

        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint parameter);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
        [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    }
}
