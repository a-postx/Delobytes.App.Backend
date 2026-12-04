using System.Net;

namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Password reset template ("auth.password_reset").
/// All interpolation in HTML is HTML-encoded; the text version stays raw.
/// </summary>
public sealed class PasswordResetTemplate
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Renders the password reset email.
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
                      <h1 style="margin:0 0 16px;font-size:22px;line-height:28px;">Сброс пароля в Delobytes</h1>
                      <p style="margin:0 0 16px;font-size:15px;line-height:22px;">Здравствуйте, {greeting}!</p>
                      <p style="margin:0 0 24px;font-size:15px;line-height:22px;">Ссылка действует {lifetime}.</p>
                      <p style="margin:0 0 24px;text-align:center;">
                        <a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;background-color:#2f6fed;color:#ffffff;text-decoration:none;padding:12px 24px;border-radius:6px;font-size:15px;">Задать новый пароль</a>
                      </p>
                      <p style="margin:0 0 24px;font-size:13px;line-height:20px;word-break:break-all;color:#555555;">
                        Если кнопка не работает, скопируйте ссылку в адресную строку:<br>
                        <a href="{WebUtility.HtmlEncode(link)}" style="color:#2f6fed;">{HtmlEncode(link)}</a>
                      </p>
                      <p style="margin:0;font-size:13px;line-height:20px;color:#777777;">Если вы не запрашивали сброс, ничего делать не нужно — пароль останется прежним.</p>
                    </td></tr>
                  </table>
                </td></tr>
              </table>
            </body>
            </html>
            """;

        string text =
            "Сброс пароля в Delobytes\n\n" +
            $"Здравствуйте, {model.DisplayName}!\n\n" +
            $"Ссылка действует {lifetime}.\n\n" +
            link +
            "\n\nЕсли вы не запрашивали сброс, ничего делать не нужно — пароль останется прежним.";

        RenderedEmailMessage rendered = new RenderedEmailMessage
        {
            Subject = "Сброс пароля в Delobytes",
            Html = html,
            Text = text,
        };

        return rendered;
    }

    private static string BuildLink(EmailTemplateModel model)
    {
        string baseUrl = model.FrontendBaseUrl.TrimEnd('/');
        return $"{baseUrl}/reset-password?token={model.Token}";
    }

    private static string HtmlEncode(string value)
        => WebUtility.HtmlEncode(value);
}
