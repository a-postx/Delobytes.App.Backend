using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Projection;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Commands;

/// <summary>Result of a sale-date cost backfill request.</summary>
public sealed class SaleCostBackfillResult
{
    /// <summary>Gets or sets the number of sold lines whose cost was requested.</summary>
    public int RequestedLines { get; init; }
}

/// <summary>
/// Re-publishes production cost requests for sold lines of a period as of their sale date. Used
/// after the order-date cost facts were replaced and when catalogue cost inputs were corrected
/// retroactively.
/// </summary>
public sealed class BackfillSaleCostsCommand : IRequest<SaleCostBackfillResult>, IRequireRole
{
    /// <summary>Gets or sets the optional channel filter.</summary>
    public Guid? ChannelId { get; set; }

    /// <summary>Gets or sets the first sale date, inclusive.</summary>
    public DateOnly From { get; set; }

    /// <summary>Gets or sets the last sale date, inclusive.</summary>
    public DateOnly To { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>Handles <see cref="BackfillSaleCostsCommand"/>.</summary>
public sealed class BackfillSaleCostsCommandHandler
    : IRequestHandler<BackfillSaleCostsCommand, SaleCostBackfillResult>
{
    private readonly IPnlLineStore _lines;
    private readonly SaleCostRequestPublisher _publisher;

    /// <param name="lines">P&amp;L line store.</param>
    /// <param name="publisher">Sale-date cost request publisher.</param>
    public BackfillSaleCostsCommandHandler(IPnlLineStore lines, SaleCostRequestPublisher publisher)
    {
        _lines = lines;
        _publisher = publisher;
    }

    /// <inheritdoc/>
    public async Task<SaleCostBackfillResult> Handle(BackfillSaleCostsCommand request, CancellationToken cancellationToken)
    {
        if (request.From > request.To)
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure("from", "Начало периода не может быть позже его конца."),
                });
        }

        IReadOnlyList<Guid> orderLineIds = await _lines.LoadSoldOrderLineIdsAsync(
            request.ChannelId,
            request.From,
            request.To,
            cancellationToken);

        int requested = await _publisher.PublishAsync(orderLineIds, force: true, cancellationToken);

        return new SaleCostBackfillResult { RequestedLines = requested };
    }
}
