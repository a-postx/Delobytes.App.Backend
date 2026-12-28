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
            .NotEmpty()
            .WithMessage("Укажите юридическое наименование.")
            .MaximumLength(500);

        RuleFor(x => x.Inn)
            .NotEmpty()
            .WithMessage("Укажите ИНН.")
            .Must(InnCheck.IsValid)
            .WithMessage("ИНН должен состоять из 10 или 12 цифр и иметь верную контрольную сумму.");

        RuleFor(x => x.Kpp)
            .Must(RussianRequisites.IsValidKpp)
            .WithMessage("КПП должен состоять из 9 цифр.")
            .When(x => !string.IsNullOrEmpty(x.Kpp));

        RuleFor(x => x.Kpp)
            .NotEmpty()
            .WithMessage("Для юридического лица укажите КПП.")
            .When(IsOrganization);

        RuleFor(x => x.Kpp)
            .Empty()
            .WithMessage("КПП не указывается для индивидуального предпринимателя.")
            .When(IsIndividual);

        RuleFor(x => x.Ogrn)
            .Must(RussianRequisites.IsValidOgrn)
            .WithMessage("ОГРН должен состоять из 13 цифр и иметь верную контрольную сумму.")
            .When(x => !string.IsNullOrEmpty(x.Ogrn));

        RuleFor(x => x.Ogrn)
            .NotEmpty()
            .WithMessage("Для юридического лица укажите ОГРН.")
            .When(IsOrganization);

        RuleFor(x => x.Ogrn)
            .Empty()
            .WithMessage("ОГРН не указывается для индивидуального предпринимателя; укажите ОГРНИП.")
            .When(IsIndividual);

        RuleFor(x => x.Ogrnip)
            .Must(RussianRequisites.IsValidOgrnip)
            .WithMessage("ОГРНИП должен состоять из 15 цифр и иметь верную контрольную сумму.")
            .When(x => !string.IsNullOrEmpty(x.Ogrnip));

        RuleFor(x => x.Ogrnip)
            .NotEmpty()
            .WithMessage("Для индивидуального предпринимателя укажите ОГРНИП.")
            .When(IsIndividual);

        RuleFor(x => x.Ogrnip)
            .Empty()
            .WithMessage("ОГРНИП не указывается для юридического лица; укажите ОГРН.")
            .When(IsOrganization);

        RuleFor(x => x.LegalAddress)
            .NotEmpty()
            .WithMessage("Укажите юридический адрес.")
            .MaximumLength(500);
    }

    private static bool IsOrganization(UpdateTenantLegalEntityCommand command)
    {
        return command.Inn != null && command.Inn.Length == 10 && InnCheck.IsValid(command.Inn);
    }

    private static bool IsIndividual(UpdateTenantLegalEntityCommand command)
    {
        return command.Inn != null && command.Inn.Length == 12 && InnCheck.IsValid(command.Inn);
    }
}
