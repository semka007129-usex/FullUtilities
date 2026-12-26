using FullUtilities.Core;
using FullUtilities.UI;

namespace FullUtilities.Modules.Dependencies;

/// <summary>Строка списка зависимостей (библиотека, пакет, SDK, среда выполнения).</summary>
public sealed class DependencyItem : ObservableObject, ISearchable
{
    private bool _isMatch;

    public required string Name { get; init; }
    public string? Version { get; init; }

    /// <summary>Название группы в списке («Python 3.14 — пакеты», «.NET — SDK» …).</summary>
    public required string Category { get; init; }

    /// <summary>Порядок группы в списке.</summary>
    public int Order { get; init; }

    /// <summary>Папка (или файл), открываемая командой «Открыть папку».</summary>
    public string? FolderPath { get; init; }

    /// <summary>Предупреждение, показываемое перед удалением.</summary>
    public string? Warning { get; init; }

    public required IDependencyProvider Provider { get; init; }

    /// <summary>Данные провайдера, нужные для удаления.</summary>
    public object? Tag { get; init; }

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "—" : Version;
    public string SearchText => $"{Name} {Category}";
    public bool IsMatch { get => _isMatch; set => Set(ref _isMatch, value); }
}

/// <summary>
/// Источник зависимостей одного типа. Новый тип (например Rust, Go, Ruby) добавляется
/// новым классом и строкой в <see cref="DependenciesView.Providers"/>.
/// </summary>
public interface IDependencyProvider
{
    Task<IReadOnlyList<DependencyItem>> ScanAsync(CancellationToken ct);

    /// <returns>true — зависимость полностью удалена.</returns>
    Task<bool> RemoveAsync(DependencyItem item, IOperationLog log, CancellationToken ct);
}
