using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Commands;

/// <summary>
/// Updates a manual periodic expense.
/// </summary>
public sealed class UpdatePnlExpenseCommand : IRequest<PnlExpenseMutationResult>, IRequireRole
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }

    public Guid? ChannelId { get; set; }

    public decimal Amount { get; set; }

    public DateOnly PeriodFrom { get; set; }

    public DateOnly PeriodTo { get; set; }

    public DateOnly? DocumentDate { get; set; }

    public string? Description { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator, Role.Manager };
}

/// <summary>Handles <see cref="UpdatePnlExpenseCommand"/>.</summary>
public sealed class UpdatePnlExpenseCommandHandler
    : IRequestHandler<UpdatePnlExpenseCommand, PnlExpenseMutationResult>
{
    private readonly IPnlExpenseStore _store;
    private readonly IUserContext _userContext;
    private readonly TimeProvider _timeProvider;

    /// <param name="store">Periodic expense store.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="timeProvider">Clock source.</param>
    public UpdatePnlExpenseCommandHandler(
        IPnlExpenseStore store,
        IUserContext userContext,
        TimeProvider timeProvider)
    {
        _store = store;
        _userContext = userContext;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseMutationResult> Handle(
        UpdatePnlExpenseCommand request,
        CancellationToken cancellationToken)
    {
        PnlExpenseEntry? entry = await _store.FindEntryAsync(request.Id, cancellationToken);

        if (entry == null)
        {
            return new PnlExpenseMutationResult { NotFound = true };
        }

        if (entry.Source != PnlExpenseSource.Manual)
        {
            throw new ValidationException(
                new[] { new ValidationFailure("id", "Импортированный расход нельзя изменить.") });
        }

        PnlExpenseValidation.Validate(
            request.Amount,
            request.PeriodFrom,
            request.PeriodTo,
            request.Description);

        PnlExpenseCategory? category = await _store.FindCategoryAsync(request.CategoryId, cancellationToken)
            ?? throw new ValidationException(
                new[] { new ValidationFailure("categoryId", "Категория расхода не найдена.") });

        entry.CategoryId = category.Id;
        entry.ChannelId = request.ChannelId;
        entry.Amount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero);
        entry.DocumentDate = request.DocumentDate ?? request.PeriodFrom;
        entry.PeriodFrom = request.PeriodFrom;
        entry.PeriodTo = request.PeriodTo;
        entry.Description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        entry.UpdatedByUserId = _userContext.UserId;
        entry.UpdatedAt = _timeProvider.GetUtcNow();

        await _store.UpdateEntryAsync(entry, cancellationToken);

        return new PnlExpenseMutationResult
        {
            Entry = PnlExpenseViewFactory.ToEntryView(entry, category),
        };
    }
}
