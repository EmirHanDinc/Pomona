using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace VMManager.Services
{
    /// <summary>
    /// Açık tema: renkler XAML'de DynamicResource ile kullanılır; uygulama kaynaklarına
    /// eklenen açık fırçalar koyu olanların yerini alır.
    /// </summary>
    public static class Theme
    {
        private static readonly Dictionary<string, string> Light = new()
        {
            ["WindowBg"] = "#F3F5F9", ["SidebarBg"] = "#FFFFFF", ["Panel"] = "#FFFFFF",
            ["Card"] = "#FFFFFF", ["CardHover"] = "#F7F9FF", ["Inset"] = "#F0F2F7",
            ["Line"] = "#E0E4EC", ["LineHover"] = "#A9B6D3", ["TextMain"] = "#161B26",
            ["Muted"] = "#5D687C", ["Accent"] = "#3D63F0", ["AccentSoft"] = "#3453CC",
            ["Success"] = "#10784F", ["Warning"] = "#8A5A00", ["Danger"] = "#C42B3A",
            ["Neutral"] = "#566074", ["ButtonBg"] = "#EEF1F7", ["ButtonLine"] = "#D8DEEA",
            ["NavText"] = "#475268", ["NavHover"] = "#F0F3F9", ["NavSelected"] = "#E6ECFD",
            ["ItemHover"] = "#E3E8F4", ["ThumbBrush"] = "#BCC5D6", ["SidebarLine"] = "#E3E7EF",
            ["LogoBg"] = "#E3E9FD", ["SubtleText"] = "#6E788C", ["IconBg"] = "#E8EDFD",
            ["BadgeUnknown"] = "#FBF0D5", ["BadgeRunning"] = "#DAF3E7",
            ["BadgeStopped"] = "#E9ECF3", ["BadgeError"] = "#FCE2E5"
        };

        public static void ApplyLight(ResourceDictionary resources)
        {
            // En üst düzeydeki girdi, birleştirilen sözlükteki koyu rengin önüne geçer.
            foreach ((string key, string value) in Light)
                resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
    }
}
