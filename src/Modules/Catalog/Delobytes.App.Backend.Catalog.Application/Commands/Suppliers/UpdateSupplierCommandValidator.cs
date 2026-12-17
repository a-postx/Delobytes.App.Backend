using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.Suppliers;

/// <summary>
/// Validates the supplier update command against the column limits of <c>Suppliers</c>.
/// INN format and uniqueness are not checked here: the supplier directory is user-maintained,
/// and the unique index on (TenantId, Inn) is the authoritative guard against duplicates.
/// </summary>
public class UpdateSupplierCommandValidator : AbstractValidator<UpdateSupplierCommand>
{
    private const int InnMaxLength = 12;
    private const int NameMaxLength = 200;
    private const int DescriptionMaxLength = 1000;
    private const int PhoneMaxLength = 50;
    private const int EmailMaxLength = 200;

    public UpdateSupplierCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty();

        RuleFor(x => x.Inn)
            .NotEmpty()
            .MaximumLength(InnMaxLength);

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(NameMaxLength);

        RuleFor(x => x.Description)
            .MaximumLength(DescriptionMaxLength)
            .When(x => x.Description != null);

        RuleFor(x => x.Phone)
            .MaximumLength(PhoneMaxLength)
            .When(x => x.Phone != null);

        RuleFor(x => x.Email)
            .MaximumLength(EmailMaxLength)
            .When(x => x.Email != null);

        RuleFor(x => x.Email)
            .EmailAddress()
            .When(x => !string.IsNullOrWhiteSpace(x.Email));
    }
}
