using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.Repair;

public sealed class RepairModule : IUtilityModule
{
    public string Id => "repair";
    public string Title => L.T("Ремонт ПК");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public bool IsTool => true;
    public FrameworkElement CreateView(IAppHost host) => new RepairView(host);
}
