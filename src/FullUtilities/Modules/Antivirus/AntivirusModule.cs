using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.Antivirus;

public sealed class AntivirusModule : IUtilityModule
{
    public string Id => "antivirus";
    public string Title => L.T("Антивирус");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public FrameworkElement CreateView(IAppHost host) => new AntivirusView(host);
}
