using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Commands;

/// <summary>
/// Deletes a manual periodic expense.
/// </summary>
public sealed class DeletePnlExpenseCommand : IRequest<PnlExpenseMutationResult>, IRequireRole
{
    public Guid Id { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator, Role.Manager };
}

/// <summary>Handles <see cref="DeletePnlExpenseCommand"/>.</summary>
public sealed class DeletePnlExpenseCommandHandler
    : IRequestHandler<DeletePnlExpenseCommand, PnlExpenseMutationResult>
{
    private readonly IPnlExpenseStore _store;

    /// <param name="store">Periodic expense store.</param>
    public DeletePnlExpenseCommandHandler(IPnlExpenseStore store)
    {
        _store = store;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseMutationResult> Handle(
        DeletePnlExpenseCommand request,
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
                new[] { new ValidationFailure("id", "Импортированный расход нельзя удалить.") });
        }

        await _store.DeleteEntryAsync(entry, cancellationToken);

        return new PnlExpenseMutationResult();
    }
}
