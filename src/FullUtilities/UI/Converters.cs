using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace FullUtilities.UI;

/// <summary>Ключ ресурса («B.Danger») → кисть из Themes/Colors.xaml.</summary>
public sealed class BrushKeyConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key ? Application.Current.TryFindResource(key) as Brush : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
