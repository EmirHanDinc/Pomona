using System;
using System.Globalization;
using System.Windows.Markup;

namespace Pomona.Services
{
    /// <summary>
    /// Arayüz dili. Kaynak metinler Türkçedir ve aynı zamanda anahtardır. Dil açılışta bir kez
    /// seçilir; değişiklik program yeniden açılınca uygulanır.
    /// </summary>
    public static class L
    {
        public static bool IsEnglish { get; private set; }

        /// <summary>"tr", "en" veya boş (Windows dili Türkçe değilse İngilizce).</summary>
        public static void Use(string language) =>
            IsEnglish = language == "en" ||
                        (language != "tr" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "tr");

        public static string T(string turkish) =>
            IsEnglish && English.Texts.TryGetValue(turkish, out string? english) ? english : turkish;

        public static string F(string turkish, params object?[] arguments) =>
            string.Format(CultureInfo.CurrentCulture, T(turkish), arguments);
    }

    /// <summary>XAML için: Text="{s:T 'Başlat'}"</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class TExtension : MarkupExtension
    {
        public TExtension(string text) => Text = text;

        [ConstructorArgument("text")]
        public string Text { get; }

        public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
    }
}
