namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Last calendar day the financial reports of one channel cover: the end of the latest loaded
/// report period. A day after it is not covered by the channel yet.
/// </summary>
public sealed class PnlChannelCoverage
{
    public Guid ChannelId { get; set; }

    public DateOnly CoveredThrough { get; set; }
}
