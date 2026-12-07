using System.Net;

namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Generic operational alert ("tenant.alert"). The caller supplies the subject and the body, so a
/// new alert type does not need its own template; the body is rendered as pre-wrapped text and every
/// interpolation is HTML-encoded.
/// </summary>
public sealed class TenantAlertTemplate
{
    /// <summary>
    /// Renders the alert email.
    /// </summary>
    /// <param name="model">Recipient and alert data.</param>
    /// <returns>The rendered message.</returns>
    public RenderedEmailMessage Render(EmailTemplateModel model)
    {
        string subject = string.IsNullOrWhiteSpace(model.AlertSubject)
            ? "Уведомление Delobytes"
            : model.AlertSubject!;

        string body = model.AlertBody ?? string.Empty;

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
                      <h1 style="margin:0 0 16px;font-size:22px;line-height:28px;">{WebUtility.HtmlEncode(subject)}</h1>
                      <p style="margin:0 0 16px;font-size:15px;line-height:22px;">Здравствуйте, {WebUtility.HtmlEncode(model.DisplayName)}!</p>
                      <div style="margin:0;font-size:15px;line-height:22px;white-space:pre-wrap;">{WebUtility.HtmlEncode(body)}</div>
                    </td></tr>
                  </table>
                </td></tr>
              </table>
            </body>
            </html>
            """;

        string text =
            subject + "\n\n" +
            $"Здравствуйте, {model.DisplayName}!\n\n" +
            body + "\n";

        return new RenderedEmailMessage
        {
            Subject = subject,
            Html = html,
            Text = text,
        };
    }
}
