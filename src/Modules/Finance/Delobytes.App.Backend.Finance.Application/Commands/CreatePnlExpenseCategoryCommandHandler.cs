using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Commands;

/// <summary>
/// Adds a custom category of periodic expenses to the tenant dictionary.
/// </summary>
public sealed class CreatePnlExpenseCategoryCommand : IRequest<PnlExpenseCategoryView>, IRequireRole
{
    public string Name { get; set; } = default!;

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator, Role.Manager };
}

/// <summary>Handles <see cref="CreatePnlExpenseCategoryCommand"/>.</summary>
public sealed class CreatePnlExpenseCategoryCommandHandler
    : IRequestHandler<CreatePnlExpenseCategoryCommand, PnlExpenseCategoryView>
{
    private readonly IPnlExpenseStore _store;
    private readonly TimeProvider _timeProvider;

    /// <param name="store">Periodic expense store.</param>
    /// <param name="timeProvider">Clock source.</param>
    public CreatePnlExpenseCategoryCommandHandler(IPnlExpenseStore store, TimeProvider timeProvider)
    {
        _store = store;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseCategoryView> Handle(
        CreatePnlExpenseCategoryCommand request,
        CancellationToken cancellationToken)
    {
        string name = request.Name?.Trim() ?? string.Empty;
        List<ValidationFailure> failures = new();

        if (name.Length == 0)
        {
            failures.Add(new ValidationFailure("name", "Укажите название категории."));
        }
        else if (name.Length > 200)
        {
            failures.Add(new ValidationFailure("name", "Название категории не может быть длиннее 200 символов."));
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        IReadOnlyList<PnlExpenseCategory> categories = await _store.GetCategoriesAsync(
            ensureSystemDefaults: true,
            cancellationToken);

        if (categories.Any(category => string.Equals(category.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ValidationException(
                new[] { new ValidationFailure("name", "Категория с таким названием уже существует.") });
        }

        PnlExpenseCategory created = new()
        {
            Id = Guid.NewGuid(),
            Code = $"custom-{Guid.NewGuid():N}",
            Name = name,
            IsSystem = false,
            SortOrder = categories.Count == 0 ? 100 : categories.Max(category => category.SortOrder) + 10,
            CreatedAt = _timeProvider.GetUtcNow(),
        };

        await _store.AddCategoryAsync(created, cancellationToken);

        return PnlExpenseViewFactory.ToCategoryView(created);
    }
}
