namespace Delobytes.App.Backend.Catalog.Application.Queries.Components;

/// <summary>
/// Derives a compact supplier label for dense lists: the legal form, quotes and a trailing
/// clarification after a colon are dropped ("ООО «Кит: Транспортная компания»" → "Кит").
/// </summary>
internal static class SupplierDisplayName
{
    private static readonly string[] LegalForms =
    {
        "ООО", "ОАО", "ЗАО", "ПАО", "АО", "ИП", "НКО", "ФГУП", "ГУП", "МУП",
    };

    private static readonly char[] QuotationChars = { '"', '«', '»', '\'', ' ' };

    public static string? ToShortName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        string value = fullName.Trim();

        foreach (string form in LegalForms)
        {
            if (value.StartsWith(form + " ", StringComparison.OrdinalIgnoreCase))
            {
                value = value[form.Length..].Trim();
                break;
            }
        }

        value = value.Trim(QuotationChars);

        int colonIndex = value.IndexOf(':');
        if (colonIndex > 0)
        {
            value = value[..colonIndex];
        }

        value = value.Trim(QuotationChars);

        return string.IsNullOrWhiteSpace(value) ? fullName.Trim() : value;
    }
}
