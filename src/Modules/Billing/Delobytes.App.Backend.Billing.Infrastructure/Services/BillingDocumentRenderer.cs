using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Renders printable HTML for invoices and acts from the immutable document snapshots.
/// </summary>
public sealed class BillingDocumentRenderer : IBillingDocumentRenderer
{
    private static readonly CultureInfo RussianCulture = CultureInfo.GetCultureInfo("ru-RU");

    /// <inheritdoc/>
    public string RenderInvoice(Invoice invoice)
    {
        return Render(invoice, isAct: false);
    }

    /// <inheritdoc/>
    public string RenderAct(Invoice invoice)
    {
        return Render(invoice, isAct: true);
    }

    private static string Render(Invoice invoice, bool isAct)
    {
        BillingPartySnapshot seller = Deserialize(invoice.SellerSnapshotJson);
        BillingPartySnapshot buyer = Deserialize(invoice.BuyerSnapshotJson);
        string documentNumber = Encode(invoice.Number);
        string documentDate = invoice.IssuedAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        string title = isAct
            ? $"Акт оказанных услуг № {documentNumber} от {documentDate}"
            : $"Счёт на оплату № {documentNumber} от {documentDate}";
        string amount = FormatMoney(invoice.Amount);
        string vatLine = invoice.VatRatePercent > 0
            ? $"В том числе НДС {invoice.VatRatePercent.ToString("0.##", CultureInfo.InvariantCulture)}% — {FormatMoney(invoice.VatAmount)} {Encode(invoice.Currency)}."
            : "Без НДС.";

        StringBuilder html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"ru\"><head><meta charset=\"utf-8\"><title>")
            .Append(Encode(title))
            .AppendLine("</title><style>body{font-family:Arial,Helvetica,sans-serif;font-size:12px;color:#111;margin:24px;}h1{font-size:16px;margin:0 0 16px;}table{width:100%;border-collapse:collapse;margin:12px 0;}th,td{border:1px solid #999;padding:6px 8px;text-align:left;vertical-align:top;}th{background:#f2f2f2;}.row{display:flex;justify-content:space-between;gap:24px;margin:12px 0;}.block{flex:1;}.muted{color:#555;}.total{font-weight:bold;font-size:14px;margin:12px 0;}.signatures{display:flex;justify-content:space-between;gap:24px;margin-top:40px;}.pre{white-space:pre-line;}</style></head><body>");
        html.Append("<h1>").Append(Encode(title)).AppendLine("</h1>");

        html.AppendLine("<div class=\"row\">");
        html.Append("<div class=\"block\"><div class=\"muted\">Поставщик (Исполнитель)</div><div class=\"pre\">")
            .Append(Encode(PartyText(seller)))
            .AppendLine("</div></div>");
        html.Append("<div class=\"block\"><div class=\"muted\">Покупатель (Заказчик)</div><div class=\"pre\">")
            .Append(Encode(PartyText(buyer)))
            .AppendLine("</div></div>");
        html.AppendLine("</div>");

        if (invoice.VatRatePercent > 0)
        {
            html.AppendLine("<p>НДС по ставке " + invoice.VatRatePercent.ToString("0.##", CultureInfo.InvariantCulture) + "%.</p>");
        }

        html.AppendLine("<table><thead><tr><th>№</th><th>Наименование услуги</th><th>Период, мес.</th><th>Сумма, " + Encode(invoice.Currency) + "</th></tr></thead><tbody>");
        html.Append("<tr><td>1</td><td>Доступ к сервису «").Append(Encode(invoice.PlanName))
            .Append("» (").Append(Encode(invoice.PlanCode)).Append(")</td><td>")
            .Append(invoice.PeriodMonths)
            .Append("</td><td>")
            .Append(amount)
            .AppendLine("</td></tr></tbody></table>");

        html.Append("<p class=\"total\">Итого к оплате: ").Append(amount).Append(' ').Append(Encode(invoice.Currency)).AppendLine("</p>");
        html.Append("<p>").Append(Encode(vatLine)).AppendLine("</p>");

        if (isAct)
        {
            html.AppendLine("<p>Услуги оказаны в полном объёме и приняты заказчиком без замечаний. Счёт-основание: № "
                + documentNumber + " от " + documentDate + ".</p>");
            html.AppendLine("<p>Дата подписания акта: " + Encode((invoice.PaidAt ?? invoice.IssuedAt).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)) + ".</p>");
        }
        else
        {
            html.AppendLine("<p>Срок оплаты: до " + Encode(invoice.DueAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)) + ".</p>");
        }

        if (!string.IsNullOrWhiteSpace(seller.DirectorName) || !string.IsNullOrWhiteSpace(seller.Ogrn))
        {
            html.AppendLine("<div class=\"signatures\"><div>Руководитель: ____________________ / " + Encode(seller.DirectorName ?? string.Empty) + " /</div><div>Бухгалтер: ____________________</div></div>");
        }
        else
        {
            html.AppendLine("<div class=\"signatures\"><div>Исполнитель: ____________________ / " + Encode(seller.LegalName) + " /</div></div>");
        }

        html.AppendLine("</body></html>");

        return html.ToString();
    }

    private static BillingPartySnapshot Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<BillingPartySnapshot>(json) ?? new BillingPartySnapshot();
        }
        catch (JsonException)
        {
            return new BillingPartySnapshot();
        }
    }

    private static string PartyText(BillingPartySnapshot party)
    {
        List<string> lines = new List<string>();
        AddLine(lines, party.LegalName);
        if (!string.IsNullOrWhiteSpace(party.Kpp))
        {
            AddLine(lines, $"ИНН {party.Inn}, КПП {party.Kpp}");
        }
        else
        {
            AddLine(lines, $"ИНН {party.Inn}");
        }

        AddLine(lines, string.IsNullOrWhiteSpace(party.Ogrn) ? null : $"ОГРН {party.Ogrn}");
        AddLine(lines, string.IsNullOrWhiteSpace(party.Ogrnip) ? null : $"ОГРНИП {party.Ogrnip}");
        AddLine(lines, party.LegalAddress);
        AddLine(lines, party.Phone is null ? null : $"Тел.: {party.Phone}");
        AddLine(lines, party.Email is null ? null : $"E-mail: {party.Email}");
        AddLine(lines, party.BankName);
        AddLine(lines, party.BankAccount is null ? null : $"Р/с {party.BankAccount}");
        AddLine(lines, party.Bik is null ? null : $"БИК {party.Bik}");
        AddLine(lines, party.CorrespondentAccount is null ? null : $"К/с {party.CorrespondentAccount}");
        return string.Join(Environment.NewLine, lines);
    }

    private static void AddLine(List<string> lines, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            lines.Add(value.Trim());
        }
    }

    private static string FormatMoney(decimal rubles)
    {
        return rubles.ToString("N2", RussianCulture);
    }

    private static string Encode(string? value)
    {
        return WebUtility.HtmlEncode(value ?? string.Empty);
    }
}
