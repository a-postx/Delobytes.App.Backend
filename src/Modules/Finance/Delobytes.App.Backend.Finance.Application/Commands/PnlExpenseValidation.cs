using FluentValidation;
using FluentValidation.Results;

namespace Delobytes.App.Backend.Finance.Application.Commands;

/// <summary>Shared validation of the periodic expense fields.</summary>
internal static class PnlExpenseValidation
{
    public static void Validate(decimal amount, DateOnly periodFrom, DateOnly periodTo, string? description)
    {
        List<ValidationFailure> failures = new();

        if (amount <= 0m)
        {
            failures.Add(new ValidationFailure("amount", "Сумма расхода должна быть больше нуля."));
        }

        if (periodFrom > periodTo)
        {
            failures.Add(new ValidationFailure("periodFrom", "Начало периода не может быть позже его конца."));
        }

        if (description != null && description.Trim().Length > 500)
        {
            failures.Add(new ValidationFailure("description", "Описание не может быть длиннее 500 символов."));
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }
}
