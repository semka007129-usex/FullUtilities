using System.Windows;
using FullUtilities.Core;

namespace FullUtilities.Modules.TaskManager;

public sealed class TaskManagerModule : IUtilityModule
{
    public string Id => "taskmanager";
    public string Title => L.T("Диспетчер задач");
    public string Glyph => "";
    public bool IsAvailable => true;
    public string? Badge => null;
    public bool IsTool => true;
    public FrameworkElement CreateView(IAppHost host) => new TaskManagerView(host);
}
