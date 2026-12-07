using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace VMManager.Converters
{
    /// <summary>
    /// Aktif sayfa parametreyle eşitse Visible (veya IsChecked için true) döndürür.
    /// </summary>
    public class PageConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = Equals(value, parameter);

            if (targetType == typeof(Visibility))
                return match ? Visibility.Visible : Visibility.Collapsed;

            return match;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
