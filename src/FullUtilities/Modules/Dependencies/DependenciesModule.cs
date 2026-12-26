using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.Dependencies;

public sealed class DependenciesModule : IUtilityModule
{
    public string Id => "dependencies";
    public string Title => L.T("Удаление зависимостей");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new DependenciesView(host);
}
