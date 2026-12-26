using FullUtilities.Modules.Antivirus;
using FullUtilities.Modules.Apps;
using FullUtilities.Modules.Dependencies;
using FullUtilities.Modules.Memory;
using FullUtilities.Modules.PcInfo;

namespace FullUtilities.Core;

/// <summary>Список всех утилит в порядке отображения в левой панели.</summary>
public static class ModuleRegistry
{
    public static IReadOnlyList<IUtilityModule> All { get; } =
    [
        new PcInfoModule(),
        new AntivirusModule(),
        new Modules.Diagnostics.DiagnosticsModule(),
        new MemoryModule(),
        new AppsModule(),
        new DependenciesModule(),

        // Инструменты (блок внизу левой панели)
        new Modules.TaskManager.TaskManagerModule(),
        new Modules.Repair.RepairModule(),
        // + кнопки «CMD» и «PowerShell» (MainWindow.BuildNavigation)
    ];
}
