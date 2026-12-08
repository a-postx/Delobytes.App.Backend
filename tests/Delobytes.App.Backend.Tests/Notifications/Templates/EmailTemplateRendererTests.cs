using System;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Application.Templates;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Notifications.Templates;

/// <summary>
/// Renders the two auth templates and checks the URL encoding, the XSS guard and the
/// expiry sentence (Q7 lifetimes are documented in the template body, not enforced here),
/// plus the purpose-to-template selection done by <see cref="EmailRenderer"/>.
/// </summary>
public class EmailTemplateRendererTests
{
    private const string BaseUrl = "https://app.delobytes.ru";
    private const string Token = "abc-123-token";

    [Theory]
    [InlineData(EmailPurpose.EmailConfirmation, "Подтвердите адрес электронной почты", "/confirm-email?token=", "24 часа")]
    [InlineData(EmailPurpose.PasswordReset, "Сброс пароля в Delobytes", "/reset-password?token=", "60 минут")]
    public void Template_ContainsLinkWithTokenAndExpiry(
        EmailPurpose purpose,
        string subject,
        string pathFragment,
        string expiry)
    {
        EmailTemplateModel model = new EmailTemplateModel
        {
            DisplayName = "Иван",
            Token = Token,
            FrontendBaseUrl = BaseUrl,
        };

        EmailRenderer renderer = new EmailRenderer();

        renderer.TryRender(purpose, model, out RenderedEmailMessage? rendered).Should().BeTrue();

        rendered!.Subject.Should().Be(subject);
        rendered.Tag.Should().Be(EmailTemplateKeys.ForPurpose(purpose));

        string expectedLink = $"{BaseUrl}{pathFragment}{Token}";
        rendered.Html.Should().Contain(expectedLink);
        rendered.Text.Should().Contain(expectedLink);
        rendered.Html.Should().Contain(expiry);
        rendered.Text.Should().Contain(expiry);
        rendered.Html.Should().NotContain("src=\"http");
    }

    [Theory]
    [InlineData(EmailPurpose.EmailConfirmation)]
    [InlineData(EmailPurpose.PasswordReset)]
    public void Template_HtmlEncodesScriptInDisplayName(EmailPurpose purpose)
    {
        const string malicious = "<script>alert(1)</script>";

        EmailTemplateModel model = new EmailTemplateModel
        {
            DisplayName = malicious,
            Token = Token,
            FrontendBaseUrl = BaseUrl,
        };

        EmailRenderer renderer = new EmailRenderer();

        renderer.TryRender(purpose, model, out RenderedEmailMessage? rendered).Should().BeTrue();

        // HTML body must not carry the raw script tag, while the plain-text body shows it literally.
        rendered!.Html.Should().NotContain(malicious);
        rendered.Html.Should().Contain("&lt;script&gt;");
        rendered.Text.Should().Contain(malicious);
    }

    [Theory]
    [InlineData(EmailPurpose.EmailConfirmation)]
    [InlineData(EmailPurpose.PasswordReset)]
    public void Template_DoesNotEmbedExternalImage(EmailPurpose purpose)
    {
        EmailTemplateModel model = new EmailTemplateModel
        {
            DisplayName = "Иван",
            Token = Token,
            FrontendBaseUrl = BaseUrl,
        };

        EmailRenderer renderer = new EmailRenderer();

        renderer.TryRender(purpose, model, out RenderedEmailMessage? rendered).Should().BeTrue();

        rendered!.Html.Should().NotContain("http://fastly");
        rendered.Html.Should().NotContain("src=\"http");
    }

    [Fact]
    public void Renderer_RejectsPurposeWithoutTemplate()
    {
        EmailTemplateModel model = new EmailTemplateModel
        {
            DisplayName = "Иван",
            Token = Token,
            FrontendBaseUrl = BaseUrl,
        };

        EmailRenderer renderer = new EmailRenderer();

        bool rendered = renderer.TryRender((EmailPurpose)99, model, out RenderedEmailMessage? message);

        rendered.Should().BeFalse();
        message.Should().BeNull();
    }
}
