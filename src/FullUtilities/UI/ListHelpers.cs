using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FullUtilities.UI;

public static class ListHelpers
{
    /// <summary>
    /// Выделяет строку списка под курсором перед открытием контекстного меню.
    /// Под курсором может оказаться не визуальный элемент (например Run внутри TextBlock),
    /// поэтому для таких элементов поднимаемся по логическому дереву.
    /// </summary>
    public static void SelectItemUnderMouse(MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep is not null and not ListBoxItem)
            dep = dep is Visual or Visual3D ? VisualTreeHelper.GetParent(dep) : LogicalTreeHelper.GetParent(dep);
        if (dep is ListBoxItem item) item.IsSelected = true;
    }
}
