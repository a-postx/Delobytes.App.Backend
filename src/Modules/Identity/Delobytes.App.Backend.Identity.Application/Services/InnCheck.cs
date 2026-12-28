namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Проверка реквизитов ИНН: только цифры, длина 10 или 12 и верная контрольная сумма.
/// </summary>
public static class InnCheck
{
    /// <summary>
    /// Проверяет, является ли строка корректным ИНН юридического (10 цифр) или физического
    /// (12 цифр) лица.
    /// </summary>
    /// <param name="inn">Проверяемое значение.</param>
    /// <returns><c>true</c>, если значение прошло проверку.</returns>
    public static bool IsValid(string? inn)
    {
        return RussianRequisites.IsValidInn(inn);
    }
}
