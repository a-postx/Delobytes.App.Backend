namespace Delobytes.App.Backend.Contracts.Accounting;

/// <summary>
/// Часовой пояс текущего тенанта и календарные даты, посчитанные в нём.
/// Тенант берётся из контекста выполнения, идентификатор не передаётся.
/// </summary>
public interface ITenantTimeService
{
    /// <summary>
    /// Возвращает часовой пояс текущего тенанта.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены.</param>
    /// <returns>Часовой пояс тенанта.</returns>
    /// <exception cref="UnauthorizedAccessException">В контексте нет тенанта.</exception>
    public Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Возвращает текущую календарную дату текущего тенанта.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены.</param>
    /// <returns>Сегодняшняя дата в календаре тенанта.</returns>
    /// <exception cref="UnauthorizedAccessException">В контексте нет тенанта.</exception>
    public Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken);
}
