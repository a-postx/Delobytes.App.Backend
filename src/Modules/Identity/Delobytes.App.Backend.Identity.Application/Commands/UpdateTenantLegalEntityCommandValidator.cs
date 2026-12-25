using Delobytes.App.Backend.Identity.Application.Services;
using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

public class UpdateTenantLegalEntityCommandValidator : AbstractValidator<UpdateTenantLegalEntityCommand>
{
    public UpdateTenantLegalEntityCommandValidator()
    {
        RuleFor(x => x.TenantId)
            .NotEmpty();

        RuleFor(x => x.LegalName)
            .MaximumLength(500)
            .When(x => x.LegalName != null);

        RuleFor(x => x.Inn)
            .Must(InnCheck.IsValid)
            .WithMessage("ИНН должен состоять из 10 или 12 цифр и иметь верную контрольную сумму.")
            .When(x => x.Inn != null);
    }
}
