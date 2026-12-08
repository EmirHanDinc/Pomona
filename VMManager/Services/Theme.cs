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
            ["WindowBg"] = "#F4F6FB", ["SidebarBg"] = "#FFFFFF", ["Panel"] = "#FFFFFF",
            ["Card"] = "#FFFFFF", ["CardHover"] = "#EEF2FF", ["Inset"] = "#F1F4F9",
            ["Line"] = "#D5DCE8", ["LineHover"] = "#8FA2CE", ["TextMain"] = "#172033",
            ["Muted"] = "#5B6880", ["Accent"] = "#4A63E7", ["AccentSoft"] = "#3F56C9",
            ["Success"] = "#127A55", ["Warning"] = "#8A5A00", ["Danger"] = "#C22F3D",
            ["Neutral"] = "#566176", ["ButtonBg"] = "#E9EDF6", ["ButtonLine"] = "#CFD7E6",
            ["NavText"] = "#46536B", ["NavHover"] = "#EEF1F8", ["NavSelected"] = "#DFE6FA",
            ["ItemHover"] = "#E4EAF8", ["ThumbBrush"] = "#B8C3D9", ["SidebarLine"] = "#DDE3EE",
            ["LogoBg"] = "#E1E7FB", ["SubtleText"] = "#6C7A94", ["IconBg"] = "#E1E7FB",
            ["BadgeUnknown"] = "#FBF0D6", ["BadgeRunning"] = "#D9F3E8",
            ["BadgeStopped"] = "#E6EAF2", ["BadgeError"] = "#FBE0E3"
        };

        public static void ApplyLight(ResourceDictionary resources)
        {
            // En üst düzeydeki girdi, birleştirilen sözlükteki koyu rengin önüne geçer.
            foreach ((string key, string value) in Light)
                resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
    }
}
