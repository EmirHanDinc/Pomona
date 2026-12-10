using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Pomona.Services
{
    /// <summary>Piksel cinsinden ekran dikdörtgeni.</summary>
    public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
    {
        public int Right => Left + Width;
        public int Bottom => Top + Height;
    }

    /// <summary>
    /// Sanal makinenin kendi penceresini (reims-vgpu açar) dışarıdan düzenler: başlık çubuğunu
    /// kaldırır, yerini ayarlar, görev çubuğunda Pomona ile birleştirir. Pencere Pomona'nın içine
    /// alınmaz; Pomona kapansa da makine ve penceresi yaşamaya devam eder.
    /// </summary>
    public static class EmulatorWindow
    {
        /// <summary>Pomona ve makine penceresi görev çubuğunda aynı simgede toplanır.</summary>
        public const string AppId = "Pomona.App";

        /// <summary>
        /// Denetim çubuğu pencerenin hemen üstüne sığacak şekilde pencerenin yeni yeri.
        /// Çalışma alanına sığmayan pencere küçültülür.
        /// </summary>
        public static ScreenRect Fit(ScreenRect window, ScreenRect work, int bar)
        {
            int width = Math.Min(window.Width, work.Width);
            int height = Math.Min(window.Height, work.Height - bar);
            int left = Math.Clamp(window.Left, work.Left, work.Right - width);
            int top = Math.Clamp(window.Top, work.Top + bar, work.Bottom - height);

            return new ScreenRect(left, top, width, height);
        }

        /// <summary>
        /// Tam ekranda çubuk gizlidir. İmleç ekranın en üstünde, çubuğun hizasına gelince çıkar
        /// (macOS menü çubuğunun köşeleri kullanılabilir kalır); çubuktan uzaklaşınca gizlenir.
        /// </summary>
        public static bool Reveal(bool shown, int x, int y, ScreenRect screen, ScreenRect bar)
        {
            bool alongside = x >= bar.Left && x < bar.Right && y >= screen.Top;

            return shown
                ? alongside && y < screen.Top + bar.Height + 24
                : alongside && y <= screen.Top + 1;
        }

        /// <summary>Sürecin görünür makine penceresi; henüz yoksa 0.</summary>
        public static nint Find(int pid)
        {
            nint found = 0;
            var title = new StringBuilder(64);

            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint owner);

                if (owner != pid || !IsWindowVisible(window))
                    return true;

                title.Clear();
                GetWindowText(window, title, title.Capacity);

                if (!title.ToString().StartsWith("Reims", StringComparison.Ordinal))
                    return true;

                found = window;
                return false;
            }, 0);

            return found;
        }

        public static bool Exists(nint window) => IsWindow(window);
        public static bool IsMinimized(nint window) => IsIconic(window);
        public static bool IsMaximized(nint window) => IsZoomed(window);
        public static nint Foreground() => GetForegroundWindow();
        public static void Activate(nint window) => SetForegroundWindow(window);
        public static void Minimize(nint window) => ShowWindowAsync(window, 6);
        public static void Unminimize(nint window) => ShowWindowAsync(window, 9);

        /// <summary>Pencerenin ekranda görünen sınırları (gölge payı hariç).</summary>
        public static ScreenRect VisibleBounds(nint window)
        {
            if (DwmGetWindowAttribute(window, 9, out Rect r, Marshal.SizeOf<Rect>()) != 0)
                GetWindowRect(window, out r);

            return r.ToScreen();
        }

        public static ScreenRect WorkArea(nint window) => Info(window).Work.ToScreen();

        /// <summary>Görev çubuğu dahil ekranın tamamı.</summary>
        public static ScreenRect Screen(nint window) => Info(window).Monitor.ToScreen();

        private static MonitorInfo Info(nint window)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            GetMonitorInfo(MonitorFromWindow(window, 2), ref info);
            return info;
        }

        public static ScreenRect Bounds(nint window)
        {
            GetWindowRect(window, out Rect r);
            return r.ToScreen();
        }

        /// <summary>Kalın kenarlık tam ekranda kaldırılır, pencereli görünümde geri konur.</summary>
        public static void SetResizeFrame(nint window, bool present)
        {
            long style = GetWindowLongPtr(window, -16);
            long wanted = present ? style | 0x00040000 : style & ~0x00040000L;

            if (wanted != style)
            {
                SetWindowLongPtr(window, -16, (nint)wanted);
                Refresh(window);
            }
        }

        public static bool HasResizeFrame(nint window) => (GetWindowLongPtr(window, -16) & 0x00040000) != 0;

        /// <summary>Çubukla tek pencere gibi dursun diye Windows 11'in köşe yuvarlaması kapatılır.</summary>
        public static void SetRoundCorners(nint window, bool round)
        {
            int preference = round ? 0 : 1;
            DwmSetWindowAttribute(window, 33, ref preference, sizeof(int));
        }

        /// <summary>Pencereyi, görünen sınırları verilen dikdörtgene gelecek şekilde taşır.</summary>
        public static void MoveVisible(nint window, ScreenRect target)
        {
            GetWindowRect(window, out Rect r);
            ScreenRect outer = r.ToScreen();
            ScreenRect visible = VisibleBounds(window);

            // NOZORDER | NOACTIVATE | ASYNCWINDOWPOS: yanıt vermeyen pencere Pomona'yı kilitlemez.
            SetWindowPos(window, 0,
                target.Left - (visible.Left - outer.Left),
                target.Top - (visible.Top - outer.Top),
                target.Width + (outer.Width - visible.Width),
                target.Height + (outer.Height - visible.Height),
                0x4 | 0x10 | 0x4000);
        }

        /// <summary>Başlık çubuğunu kaldırır; geri koymak için gereken eski stili döndürür.</summary>
        public static long RemoveCaption(nint window)
        {
            long style = GetWindowLongPtr(window, -16);
            const long caption = 0x00C00000;

            if ((style & caption) != 0)
            {
                SetWindowLongPtr(window, -16, (nint)(style & ~caption));
                Refresh(window);
            }

            return style;
        }

        public static bool HasCaption(nint window) => (GetWindowLongPtr(window, -16) & 0x00C00000) == 0x00C00000;

        public static void RestoreStyle(nint window, long style)
        {
            long current = GetWindowLongPtr(window, -16);
            SetWindowLongPtr(window, -16, (nint)(current | (style & 0x00C00000)));
            Refresh(window);
        }

        // NOSIZE | NOMOVE | NOZORDER | NOACTIVATE | FRAMECHANGED | ASYNCWINDOWPOS
        private static void Refresh(nint window) =>
            SetWindowPos(window, 0, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x4000);

        /// <summary>Çubuğu makine penceresinin hemen önüne getirir; odağı almaz.</summary>
        public static void StackAbove(nint bar, nint window, bool front)
        {
            const uint flags = 0x1 | 0x2 | 0x10 | 0x4000;

            if (front)
            {
                SetWindowPos(bar, -1, 0, 0, 0, 0, flags);
            }
            else
            {
                SetWindowPos(bar, -2, 0, 0, 0, 0, flags);
                SetWindowPos(window, bar, 0, 0, 0, 0, flags);
            }
        }

        // NOZORDER | NOACTIVATE | ASYNCWINDOWPOS
        public static void Place(nint window, ScreenRect target) =>
            SetWindowPos(window, 0, target.Left, target.Top, target.Width, target.Height, 0x4 | 0x10 | 0x4000);

        /// <summary>Tıklanınca odağı almayan, görev çubuğunda görünmeyen pencere.</summary>
        public static void MakeToolbar(nint bar) =>
            SetWindowLongPtr(bar, -20, (nint)(GetWindowLongPtr(bar, -20) | 0x08000000 | 0x80));

        public static (int X, int Y) Cursor()
        {
            GetCursorPos(out Point p);
            return (p.X, p.Y);
        }

        // GÖREV ÇUBUĞU

        public static void SetProcessAppId() => SetCurrentProcessExplicitAppUserModelID(AppId);

        /// <summary>Boş değer pencereyi kendi simgesine geri döndürür.</summary>
        public static void SetAppId(nint window, string? id)
        {
            Guid iid = typeof(IPropertyStore).GUID;

            if (SHGetPropertyStoreForWindow(window, ref iid, out IPropertyStore store) != 0)
                return;

            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new PropVariant();

            if (id != null)
            {
                value.Type = 31; // VT_LPWSTR
                value.Pointer = Marshal.StringToCoTaskMemUni(id);
            }

            store.SetValue(ref key, ref value);
            store.Commit();
            Marshal.FreeCoTaskMem(value.Pointer);
            Marshal.ReleaseComObject(store);
        }

        // OLAYLAR

        public delegate void WinEvent(
            nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time);

        /// <summary>Olaylar çağıran iş parçacığının ileti döngüsünde gelir.</summary>
        public static nint Hook(uint first, uint last, WinEvent handler, int pid = 0) =>
            SetWinEventHook(first, last, 0, handler, (uint)pid, 0, 0);

        public static void Unhook(nint hook) => UnhookWinEvent(hook);

        // WIN32

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
            public ScreenRect ToScreen() => new(Left, Top, Right - Left, Bottom - Top);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort Type, Reserved1, Reserved2, Reserved3;
            public nint Pointer, Extra;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        private delegate bool WindowCallback(nint window, nint parameter);

        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint parameter);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int capacity);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
        [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
        [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent handler, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect rect, int size);
        [DllImport("shell32.dll")] private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, out IPropertyStore store);
    }
}
