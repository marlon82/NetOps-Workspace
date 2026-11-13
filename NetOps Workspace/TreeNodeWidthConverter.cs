using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ACLISessionManager.Wpf
{
    public sealed class TreeNodeWidthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is double width) || double.IsNaN(width) || double.IsInfinity(width)) return 100d;
            // Reserve room for the TreeViewItem expander and the right-side scrollbar/padding.
            return Math.Max(100d, width - 28d);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
    }
}
