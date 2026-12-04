namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Text fragments shared by the templates, so the copy is derived from a single constant instead
/// of being repeated next to it.
/// </summary>
internal static class TemplateText
{
    /// <summary>
    /// Describes a link lifetime the way the templates phrase it: whole hours from one day up,
    /// minutes below that.
    /// </summary>
    /// <param name="lifetime">The lifetime declared by the template.</param>
    /// <returns>The phrase without a trailing period, e.g. "24 часа" or "60 минут".</returns>
    public static string DescribeLifetime(TimeSpan lifetime)
    {
        if (lifetime >= TimeSpan.FromDays(1) && lifetime.Ticks % TimeSpan.TicksPerHour == 0)
        {
            int hours = (int)lifetime.TotalHours;
            return $"{hours} {Plural(hours, "час", "часа", "часов")}";
        }

        int minutes = (int)lifetime.TotalMinutes;
        return $"{minutes} {Plural(minutes, "минута", "минуты", "минут")}";
    }

    private static string Plural(int value, string one, string few, string many)
    {
        int lastTwo = value % 100;

        if (lastTwo is >= 11 and <= 14)
        {
            return many;
        }

        return (value % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many,
        };
    }
}
