using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VMManager.Services
{
    /// <summary>Windows başlık çubuğunu temanın rengine uydurur.</summary>
    public static class TitleBar
    {
        private const int ImmersiveDarkMode = 20;
        private const int CaptionColor = 35;

        public static void Match(Window window)
        {
            window.SourceInitialized += (_, _) =>
            {
                if (window.Background is not SolidColorBrush background)
                    return;

                Color color = background.Color;
                IntPtr handle = new WindowInteropHelper(window).Handle;

                int dark = color.R + color.G + color.B < 384 ? 1 : 0;
                int caption = color.R | color.G << 8 | color.B << 16;

                // Eski Windows sürümlerinde bu öznitelikler yok sayılır.
                DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref dark, sizeof(int));
                DwmSetWindowAttribute(handle, CaptionColor, ref caption, sizeof(int));
            };
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(
            IntPtr window, int attribute, ref int value, int size);
    }
}
