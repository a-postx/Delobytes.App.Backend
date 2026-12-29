using Delobytes.App.Backend.Contracts.Accounting;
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
/// Creates a manual periodic expense.
/// </summary>
public sealed class CreatePnlExpenseCommand : IRequest<PnlExpenseEntryView>, IRequireRole
{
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

/// <summary>Handles <see cref="CreatePnlExpenseCommand"/>.</summary>
public sealed class CreatePnlExpenseCommandHandler
    : IRequestHandler<CreatePnlExpenseCommand, PnlExpenseEntryView>
{
    private readonly IPnlExpenseStore _store;
    private readonly ITenantSettingsProvider _settingsProvider;
    private readonly IUserContext _userContext;
    private readonly TimeProvider _timeProvider;

    /// <param name="store">Periodic expense store.</param>
    /// <param name="settingsProvider">Tenant accounting settings provider.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="timeProvider">Clock source.</param>
    public CreatePnlExpenseCommandHandler(
        IPnlExpenseStore store,
        ITenantSettingsProvider settingsProvider,
        IUserContext userContext,
        TimeProvider timeProvider)
    {
        _store = store;
        _settingsProvider = settingsProvider;
        _userContext = userContext;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseEntryView> Handle(
        CreatePnlExpenseCommand request,
        CancellationToken cancellationToken)
    {
        PnlExpenseValidation.Validate(
            request.Amount,
            request.PeriodFrom,
            request.PeriodTo,
            request.Description);

        PnlExpenseCategory? category = await _store.FindCategoryAsync(request.CategoryId, cancellationToken)
            ?? throw new ValidationException(
                new[] { new ValidationFailure("categoryId", "Категория расхода не найдена.") });

        TenantAccountingSettings settings =
            await _settingsProvider.GetAccountingSettingsAsync(cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        PnlExpenseEntry entry = new()
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = request.ChannelId,
            Amount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero),
            Direction = PnlEntryDirection.Expense,
            Currency = settings.Currency,
            DocumentDate = request.DocumentDate ?? request.PeriodFrom,
            PeriodFrom = request.PeriodFrom,
            PeriodTo = request.PeriodTo,
            Source = PnlExpenseSource.Manual,
            Description = NormalizeDescription(request.Description),
            CreatedByUserId = _userContext.UserId,
            CreatedAt = now,
        };

        await _store.AddEntryAsync(entry, cancellationToken);

        return PnlExpenseViewFactory.ToEntryView(entry, category);
    }

    private static string? NormalizeDescription(string? description)
    {
        return string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }
}
