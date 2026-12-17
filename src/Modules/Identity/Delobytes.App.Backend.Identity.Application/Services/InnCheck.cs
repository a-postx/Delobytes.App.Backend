namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Проверка реквизитов ИНН: только цифры, длина 10 или 12 и верная контрольная сумма.
/// </summary>
public static class InnCheck
{
    private static readonly int[] TenDigitCoefficients = { 2, 4, 10, 3, 5, 9, 4, 6, 8 };
    private static readonly int[] TwelveDigitFirstCoefficients = { 7, 2, 4, 10, 3, 5, 9, 4, 6, 8 };
    private static readonly int[] TwelveDigitSecondCoefficients = { 3, 7, 2, 4, 10, 3, 5, 9, 4, 6, 8 };

    /// <summary>
    /// Проверяет, является ли строка корректным ИНН юридического (10 цифр) или физического
    /// (12 цифр) лица.
    /// </summary>
    /// <param name="inn">Проверяемое значение.</param>
    /// <returns><c>true</c>, если значение прошло проверку.</returns>
    public static bool IsValid(string? inn)
    {
        if (string.IsNullOrEmpty(inn))
        {
            return false;
        }

        foreach (char symbol in inn)
        {
            if (symbol < '0' || symbol > '9')
            {
                return false;
            }
        }

        if (inn.Length == 10)
        {
            return ComputeCheckDigit(inn, TenDigitCoefficients) == inn[9] - '0';
        }

        if (inn.Length == 12)
        {
            return ComputeCheckDigit(inn, TwelveDigitFirstCoefficients) == inn[10] - '0'
                && ComputeCheckDigit(inn, TwelveDigitSecondCoefficients) == inn[11] - '0';
        }

        return false;
    }

    private static int ComputeCheckDigit(string inn, int[] coefficients)
    {
        int sum = 0;

        for (int index = 0; index < coefficients.Length; index++)
        {
            sum += (inn[index] - '0') * coefficients[index];
        }

        return (sum % 11) % 10;
    }
}
