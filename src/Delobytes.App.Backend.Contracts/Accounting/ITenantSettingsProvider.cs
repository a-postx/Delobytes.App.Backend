namespace Delobytes.App.Backend.Contracts.Accounting;

/// <summary>
/// Провайдер настроек учёта и налогового профиля текущего тенанта для других модулей.
/// </summary>
public interface ITenantSettingsProvider
{
    /// <summary>
    /// Возвращает валюту и часовой пояс текущего тенанта.
    /// </summary>
    /// <returns>Настройки учёта тенанта.</returns>
    /// <exception cref="UnauthorizedAccessException">В контексте нет тенанта.</exception>
    public Task<TenantAccountingSettings> GetAccountingSettingsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Возвращает всю историю налоговых профилей текущего тенанта по возрастанию <c>ValidFrom</c>.
    /// </summary>
    /// <returns>
    /// Профили, упорядоченные по <c>ValidFrom</c> по возрастанию; пустой список, если профилей нет.
    /// Отчёты за длинный период разрешают профиль на каждую дату из одной загрузки вместо запроса
    /// на каждую уникальную дату.
    /// </returns>
    public Task<IReadOnlyList<TenantTaxProfileSnapshot>> GetTaxProfileHistoryAsync(CancellationToken cancellationToken);
}
