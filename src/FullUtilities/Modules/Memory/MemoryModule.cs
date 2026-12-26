using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.Memory;

public sealed class MemoryModule : IUtilityModule
{
    public string Id => "memory";
    public string Title => L.T("Использование памяти");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new MemoryView(host);
}
