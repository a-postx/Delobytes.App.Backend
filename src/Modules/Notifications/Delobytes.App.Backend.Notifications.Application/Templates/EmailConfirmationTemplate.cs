using System.Net;

namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Confirmation email template ("auth.email_confirmation").
/// All interpolation in HTML is HTML-encoded; the text version stays raw.
/// </summary>
public sealed class EmailConfirmationTemplate
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// Renders the confirmation email.
    /// </summary>
    /// <param name="model">Recipient and link data.</param>
    /// <returns>The rendered message.</returns>
    public RenderedEmailMessage Render(EmailTemplateModel model)
    {
        string greeting = HtmlEncode(model.DisplayName);
        string link = BuildLink(model);
        string lifetime = TemplateText.DescribeLifetime(TokenLifetime);

        string html =
            $"""
            <!DOCTYPE html>
            <html lang="ru">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"></head>
            <body style="margin:0;padding:0;background-color:#f4f4f4;font-family:Arial,Helvetica,sans-serif;color:#222222;">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color:#f4f4f4;">
                <tr><td align="center" style="padding:32px 16px;">
                  <table role="presentation" width="600" cellpadding="0" cellspacing="0" style="max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;">
                    <tr><td style="padding:32px;">
                      <h1 style="margin:0 0 16px;font-size:22px;line-height:28px;">Подтвердите адрес электронной почты</h1>
                      <p style="margin:0 0 16px;font-size:15px;line-height:22px;">Здравствуйте, {greeting}!</p>
                      <p style="margin:0 0 24px;font-size:15px;line-height:22px;">Ссылка действует {lifetime}.</p>
                      <p style="margin:0 0 24px;text-align:center;">
                        <a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;background-color:#2f6fed;color:#ffffff;text-decoration:none;padding:12px 24px;border-radius:6px;font-size:15px;">Подтвердить адрес</a>
                      </p>
                      <p style="margin:0 0 24px;font-size:13px;line-height:20px;word-break:break-all;color:#555555;">
                        Если кнопка не работает, скопируйте ссылку в адресную строку:<br>
                        <a href="{WebUtility.HtmlEncode(link)}" style="color:#2f6fed;">{HtmlEncode(link)}</a>
                      </p>
                      <p style="margin:0;font-size:13px;line-height:20px;color:#777777;">Если вы не регистрировались в Delobytes, проигнорируйте письмо.</p>
                    </td></tr>
                  </table>
                </td></tr>
              </table>
            </body>
            </html>
            """;

        string text =
            "Подтвердите адрес электронной почты\n\n" +
            $"Здравствуйте, {model.DisplayName}!\n\n" +
            $"Ссылка действует {lifetime}.\n\n" +
            link +
            "\n\nЕсли вы не регистрировались в Delobytes, проигнорируйте письмо.";

        RenderedEmailMessage rendered = new RenderedEmailMessage
        {
            Subject = "Подтвердите адрес электронной почты",
            Html = html,
            Text = text,
        };

        return rendered;
    }

    private static string BuildLink(EmailTemplateModel model)
    {
        string baseUrl = model.FrontendBaseUrl.TrimEnd('/');
        return $"{baseUrl}/confirm-email?token={model.Token}";
    }

    private static string HtmlEncode(string value)
        => WebUtility.HtmlEncode(value);
}
