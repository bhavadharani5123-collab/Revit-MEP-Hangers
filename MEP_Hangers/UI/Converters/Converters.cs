using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using MEP_Hangers.Domain.Enums;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using SystemVisibility = System.Windows.Visibility;

namespace MEP_Hangers.UI.Converters
{
    public class StatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is SupportStatus status)
            {
                return status switch
                {
                    SupportStatus.Clear => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981")),
                    SupportStatus.Placed => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#059669")),
                    SupportStatus.Warning => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F59E0B")),
                    SupportStatus.Clash => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444")),
                    SupportStatus.NoSlabFound => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#DC2626")),
                    SupportStatus.Failed => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#B91C1C")),
                    SupportStatus.Invalid => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444")),
                    _ => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#6B7280"))
                };
            }

            if (value is ClashStatus clashStatus)
            {
                return clashStatus switch
                {
                    ClashStatus.Clear => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981")),
                    ClashStatus.Warning => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F59E0B")),
                    ClashStatus.Clash => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444")),
                    _ => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#6B7280"))
                };
            }

            if (value is string str)
            {
                if (str.Equals("READY", StringComparison.OrdinalIgnoreCase)) return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981"));
                if (str.Equals("ANALYZING", StringComparison.OrdinalIgnoreCase)) return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#3B82F6"));
                if (str.Equals("COMPLETED", StringComparison.OrdinalIgnoreCase)) return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#059669"));
                if (str.Contains("CLASH", StringComparison.OrdinalIgnoreCase)) return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444"));
            }

            return Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public class StatusToBadgeBgConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string s = value?.ToString() ?? "";
            if (s.IndexOf("Clear", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Placed", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#DCFCE7"));
            if (s.IndexOf("Clash", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("NoSlab", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#FEE2E2"));
            if (s.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#FEF3C7"));

            return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F1F5F9"));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public class StatusToBadgeFgConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string s = value?.ToString() ?? "";
            if (s.IndexOf("Clear", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Placed", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#15803D"));
            if (s.IndexOf("Clash", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("NoSlab", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#B91C1C"));
            if (s.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0)
                return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#B45309"));

            return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#475569"));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool b)
            {
                bool isInverse = parameter is string p && p.Equals("Inverse", StringComparison.OrdinalIgnoreCase);
                bool finalVal = isInverse ? !b : b;
                return finalVal ? SystemVisibility.Visible : SystemVisibility.Collapsed;
            }
            return SystemVisibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }
}
