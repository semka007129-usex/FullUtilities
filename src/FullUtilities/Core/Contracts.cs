using System.Windows;
using FullUtilities.UI.Controls;

namespace FullUtilities.Core;

/// <summary>
/// Утилита (раздел левой панели). Чтобы добавить новый инструмент, реализуйте этот
/// интерфейс и зарегистрируйте экземпляр в <see cref="ModuleRegistry"/>.
/// </summary>
public interface IUtilityModule
{
    /// <summary>Уникальный идентификатор (используется для сохранения последнего раздела).</summary>
    string Id { get; }

    /// <summary>Название в левой панели.</summary>
    string Title { get; }

    /// <summary>Символ шрифта Segoe Fluent Icons.</summary>
    string Glyph { get; }

    /// <summary>false — кнопка в левой панели неактивна (раздел в разработке).</summary>
    bool IsAvailable { get; }

    /// <summary>Короткая метка рядом с названием (например «скоро»), или null.</summary>
    string? Badge { get; }

    /// <summary>true — кнопка показывается в блоке «Инструменты» внизу левой панели.</summary>
    bool IsTool => false;

    /// <summary>Создаёт представление раздела. Вызывается один раз, затем представление кэшируется.</summary>
    FrameworkElement CreateView(IAppHost host);
}

/// <summary>Представление, умеющее перезагружать данные (меню «Управление → Обновить»).</summary>
public interface IRefreshableView
{
    Task RefreshAsync();
}

/// <summary>Сервисы главного окна, доступные модулям.</summary>
public interface IAppHost
{
    Window Window { get; }
    OperationOverlay Overlay { get; }
    void SetStatus(string text);
}

public enum LogKind { Info, Success, Warning, Error }

/// <summary>Журнал длительной операции (реализуется окном прогресса).</summary>
public interface IOperationLog
{
    void SetStatus(string text);
    void Log(LogKind kind, string text);
}
