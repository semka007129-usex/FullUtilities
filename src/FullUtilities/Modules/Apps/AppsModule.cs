using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.Apps;

public sealed class AppsModule : IUtilityModule
{
    public string Id => "apps";
    public string Title => L.T("Удаление приложений");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new AppsView(host);
}
