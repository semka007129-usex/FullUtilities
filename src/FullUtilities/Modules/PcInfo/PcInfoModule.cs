using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.PcInfo;

public sealed class PcInfoModule : IUtilityModule
{
    public string Id => "pcinfo";
    public string Title => L.T("Сведения о ПК");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new PcInfoView(host);
}
