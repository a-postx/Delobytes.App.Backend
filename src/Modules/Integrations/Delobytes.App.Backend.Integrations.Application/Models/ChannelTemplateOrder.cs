using Delobytes.App.Backend.Integrations.Domain.Entities;

namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// Deterministic presentation order of the marketplace cards: Wildberries, Ozon, Яндекс.Кит, then the
/// rest alphabetically. The database returns rows in arbitrary order, which made the catalogue look
/// shuffled between requests.
/// </summary>
public static class ChannelTemplateOrder
{
    private static readonly string[] Preferred =
    {
        "wildberries",
        "ozon",
        "yandex.kit",
    };

    public static List<SystemChannelTemplate> Sort(IEnumerable<SystemChannelTemplate> templates)
    {
        return templates
            .OrderBy(Rank)
            .ThenBy(template => template.DisplayName, StringComparer.Ordinal)
            .ToList();
    }

    private static int Rank(SystemChannelTemplate template)
    {
        for (int index = 0; index < Preferred.Length; index++)
        {
            if (string.Equals(template.Code, Preferred[index], StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return Preferred.Length;
    }
}
