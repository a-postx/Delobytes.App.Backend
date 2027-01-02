using Delobytes.App.Backend.Finance.Application.Models;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Last day one channel's financial reports cover within the requested scope.</summary>
public sealed class PnlCoverageChannelView
{
    public Guid ChannelId { get; set; }

    public DateOnly CoveredThrough { get; set; }
}

/// <summary>A calendar day the period still expects data for, with the channels that miss it.</summary>
public sealed class PnlCoverageDayView
{
    public DateOnly Date { get; set; }

    public List<Guid> ChannelIds { get; set; } = new();
}

/// <summary>
/// Data coverage of a period: which days still wait for a channel's financial report and how far
/// every channel covers the period. A day is expected only once it is over in the tenant calendar,
/// so today and future days never count as missing.
/// </summary>
public sealed class PnlCoverageView
{
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public int PeriodDays { get; set; }

    public int UncoveredDays { get; set; }

    /// <summary>Gets or sets a value indicating whether every expected day of the period is covered.</summary>
    public bool IsComplete { get; set; } = true;

    /// <summary>
    /// Gets or sets the last day of the period every channel covers: the end of the longest complete
    /// stretch starting at <see cref="From"/>, or null when not even the first day is covered.
    /// </summary>
    public DateOnly? CoveredThrough { get; set; }

    public List<PnlCoverageChannelView> Channels { get; set; } = new();

    public List<PnlCoverageDayView> Days { get; set; } = new();
}

/// <summary>Folds per-channel covered dates into the coverage view of a period. Pure.</summary>
internal static class PnlCoverageBuilder
{
    public static PnlCoverageView Build(
        IReadOnlyList<PnlChannelCoverage> channelCoverage,
        DateOnly? from,
        DateOnly? to,
        DateOnly today)
    {
        PnlCoverageView view = new();

        if (!from.HasValue || !to.HasValue || from.Value > to.Value)
        {
            return view;
        }

        view.From = from.Value;
        view.To = to.Value;
        view.PeriodDays = to.Value.DayNumber - from.Value.DayNumber + 1;
        view.Channels = channelCoverage
            .OrderBy(channel => channel.ChannelId)
            .Select(channel => new PnlCoverageChannelView
            {
                ChannelId = channel.ChannelId,
                CoveredThrough = channel.CoveredThrough,
            })
            .ToList();

        if (view.Channels.Count == 0)
        {
            return view;
        }

        DateOnly minCovered = view.Channels.Min(channel => channel.CoveredThrough);
        DateOnly coveredTo = minCovered < to.Value ? minCovered : to.Value;
        view.CoveredThrough = coveredTo >= from.Value ? coveredTo : null;

        // A day is expected only once it has ended in the tenant calendar: today's accruals arrive
        // tomorrow and must never be reported as missing.
        DateOnly expectedTo = today.AddDays(-1);
        if (expectedTo > to.Value)
        {
            expectedTo = to.Value;
        }

        if (expectedTo >= from.Value)
        {
            Dictionary<DateOnly, List<Guid>> missing = new();

            foreach (PnlChannelCoverage channel in channelCoverage)
            {
                DateOnly start = channel.CoveredThrough.AddDays(1) > from.Value
                    ? channel.CoveredThrough.AddDays(1)
                    : from.Value;

                for (DateOnly day = start; day <= expectedTo; day = day.AddDays(1))
                {
                    if (!missing.TryGetValue(day, out List<Guid>? channelIds))
                    {
                        channelIds = new List<Guid>();
                        missing.Add(day, channelIds);
                    }

                    channelIds.Add(channel.ChannelId);
                }
            }

            view.Days = missing
                .OrderBy(pair => pair.Key)
                .Select(pair => new PnlCoverageDayView
                {
                    Date = pair.Key,
                    ChannelIds = pair.Value.OrderBy(id => id).ToList(),
                })
                .ToList();
        }

        view.UncoveredDays = view.Days.Count;
        view.IsComplete = view.UncoveredDays == 0;

        return view;
    }
}
