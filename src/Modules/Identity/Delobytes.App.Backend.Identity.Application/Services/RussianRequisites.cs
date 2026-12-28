namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Format and checksum checks for Russian taxpayer and registration identifiers.
/// </summary>
public static class RussianRequisites
{
    private static readonly int[] TenDigitInnCoefficients = { 2, 4, 10, 3, 5, 9, 4, 6, 8 };
    private static readonly int[] TwelveDigitInnFirstCoefficients = { 7, 2, 4, 10, 3, 5, 9, 4, 6, 8 };
    private static readonly int[] TwelveDigitInnSecondCoefficients = { 3, 7, 2, 4, 10, 3, 5, 9, 4, 6, 8 };

    /// <summary>
    /// Checks that the value is a valid INN of a legal entity (10 digits) or of an individual
    /// (12 digits), including the check digits.
    /// </summary>
    /// <param name="inn">Value to check.</param>
    /// <returns><see langword="true"/> when the value is valid.</returns>
    public static bool IsValidInn(string? inn)
    {
        if (!IsDigits(inn, 10) && !IsDigits(inn, 12))
        {
            return false;
        }

        if (inn!.Length == 10)
        {
            return ComputeInnCheckDigit(inn, TenDigitInnCoefficients) == inn[9] - '0';
        }

        return ComputeInnCheckDigit(inn, TwelveDigitInnFirstCoefficients) == inn[10] - '0'
            && ComputeInnCheckDigit(inn, TwelveDigitInnSecondCoefficients) == inn[11] - '0';
    }

    /// <summary>
    /// Checks that the INN belongs to a legal entity (10 digits).
    /// </summary>
    public static bool IsOrganizationInn(string? inn)
    {
        return IsValidInn(inn) && inn!.Length == 10;
    }

    /// <summary>
    /// Checks that the INN belongs to an individual entrepreneur or a self-employed person
    /// (12 digits).
    /// </summary>
    public static bool IsIndividualInn(string? inn)
    {
        return IsValidInn(inn) && inn!.Length == 12;
    }

    /// <summary>
    /// KPP is assigned only to organizations; it consists of 9 digits.
    /// </summary>
    public static bool IsValidKpp(string? kpp)
    {
        return IsDigits(kpp, 9);
    }

    /// <summary>
    /// Checks the 13-digit OGRN of an organization, including the check digit.
    /// </summary>
    public static bool IsValidOgrn(string? ogrn)
    {
        if (!IsDigits(ogrn, 13))
        {
            return false;
        }

        long firstTwelve = long.Parse(ogrn![..12], System.Globalization.CultureInfo.InvariantCulture);
        int expected = (int)(firstTwelve % 11) % 10;
        return expected == ogrn[12] - '0';
    }

    /// <summary>
    /// Checks the 15-digit OGRNIP of an individual entrepreneur, including the check digit.
    /// </summary>
    public static bool IsValidOgrnip(string? ogrnip)
    {
        if (!IsDigits(ogrnip, 15))
        {
            return false;
        }

        long firstFourteen = long.Parse(ogrnip![..14], System.Globalization.CultureInfo.InvariantCulture);
        int expected = (int)(firstFourteen % 13) % 10;
        return expected == ogrnip[14] - '0';
    }

    private static bool IsDigits(string? value, int length)
    {
        if (string.IsNullOrEmpty(value) || value.Length != length)
        {
            return false;
        }

        foreach (char symbol in value)
        {
            if (symbol < '0' || symbol > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static int ComputeInnCheckDigit(string inn, int[] coefficients)
    {
        int sum = 0;

        for (int index = 0; index < coefficients.Length; index++)
        {
            sum += (inn[index] - '0') * coefficients[index];
        }

        return (sum % 11) % 10;
    }
}
