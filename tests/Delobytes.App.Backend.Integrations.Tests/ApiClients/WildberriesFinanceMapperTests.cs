using System.Text.Json;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries.Dtos;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

/// <summary>
/// Tests for the Wildberries finance mapper. The fixtures are live rows: the field names, the money
/// formats and the sign of the commission composite are all taken from a real report.
/// </summary>
public class WildberriesFinanceMapperTests
{
    private const string FixtureA = """
    [
      {
        "reportId": 799692300,
        "dateFrom": "2026-07-27",
        "dateTo": "2026-08-02",
        "createDate": "2026-08-03",
        "currency": "RUB",
        "rrdId": 3131711029842,
        "nmId": 174371959,
        "srid": "eBl.rbcae8cd5eb1f4ed7848aed79801a9d95.0.0",
        "sellerOperName": "Логистика",
        "saleDt": "2026-08-01T03:08:01Z",
        "rrDate": "2026-08-01",
        "retailAmount": "0",
        "retailPriceWithDisc": "0",
        "acquiringFee": "0",
        "vw": "0",
        "vwNds": "0",
        "ppvzReward": "0",
        "forPay": "0",
        "deliveryService": "53.84"
      },
      {
        "reportId": 799692300,
        "dateFrom": "2026-07-27",
        "dateTo": "2026-08-02",
        "createDate": "2026-08-03",
        "currency": "RUB",
        "rrdId": 3131711029843,
        "nmId": 174371959,
        "srid": "eBl.rbcae8cd5eb1f4ed7848aed79801a9d95.0.0",
        "sellerOperName": "Продажа",
        "saleDt": "2026-08-01T03:08:01Z",
        "rrDate": "2026-08-01",
        "retailAmount": "204",
        "retailPriceWithDisc": "340",
        "commissionPercent": 34.5,
        "acquiringFee": "8.16",
        "vw": "-21.0991803278688525",
        "vwNds": "-4.64",
        "ppvzReward": "7.041",
        "forPay": "214.54",
        "deliveryService": "0"
      }
    ]
    """;

    [Fact]
    public void Map_FixtureA_ProducesTheExpectedEntries()
    {
        WildberriesFinanceMappingResult result = Map(FixtureA);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.RowsWithoutSrid.Should().Be(0);
        result.Diagnostics.RowsWithoutRrDate.Should().Be(0);
        result.Diagnostics.Reversals.Should().Be(0);
        result.Diagnostics.SplitFallbacks.Should().Be(0);

        result.Entries.Should().HaveCount(7);

        result.Entries.Should().OnlyContain(e => e.Source == FinanceEntrySource.WbReport);
        result.Entries.Should().OnlyContain(e => e.ReportInstanceKey == "799692300:2026-08-03");
        result.Entries.Should().OnlyContain(e => e.ExternalLineId == "eBl.rbcae8cd5eb1f4ed7848aed79801a9d95.0.0");
        result.Entries.Should().OnlyContain(e => e.ExternalProductId == "174371959");
        result.Entries.Should().OnlyContain(e => e.Currency == "RUB");
        result.Entries.Should().OnlyContain(e => e.DocumentDate == new DateOnly(2026, 8, 1));
        result.Entries.Should().OnlyContain(e => e.PeriodFrom == new DateOnly(2026, 7, 27));
        result.Entries.Should().OnlyContain(e => e.PeriodTo == new DateOnly(2026, 8, 2));

        AssertEntry(result, "3131711029842", FinanceEntryKind.Component, FinanceEntryType.Logistics, 53.84m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3131711029842", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 53.84m, FinanceEntryDirection.Expense);

        // The buyer paid 204 of the seller's price 340: Wildberries financed the 40 % difference,
        // and the commission is 34.5 % of 340. 204 + 136 - 117.3 - 8.16 = 214.54, which is forPay.
        AssertEntry(result, "3131711029843", FinanceEntryKind.Component, FinanceEntryType.Sale, 204m, FinanceEntryDirection.Income);
        AssertEntry(result, "3131711029843", FinanceEntryKind.Component, FinanceEntryType.Compensation, 136m, FinanceEntryDirection.Income);
        AssertEntry(result, "3131711029843", FinanceEntryKind.Component, FinanceEntryType.Commission, 117.3m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3131711029843", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 8.16m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3131711029843", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 214.54m, FinanceEntryDirection.Income);

        decimal netRevenue = result.Entries
            .Where(e => e.Kind == FinanceEntryKind.Component)
            .Sum(e => e.Direction == FinanceEntryDirection.Income ? e.Amount : -e.Amount);

        decimal controlTotal = result.Entries
            .Where(e => e.Kind == FinanceEntryKind.ControlTotal)
            .Sum(e => e.Direction == FinanceEntryDirection.Income ? e.Amount : -e.Amount);

        netRevenue.Should().Be(160.70m);
        controlTotal.Should().Be(160.70m);
        Math.Abs(netRevenue - controlTotal).Should().BeLessThan(0.01m);
    }

    [Fact]
    public void Map_DeliveryOperation_ProducesLogisticsAndPayoutEntries()
    {
        string json = """
        [
          {
            "reportId": 932226566,
            "dateFrom": "2026-12-07",
            "dateTo": "2026-12-13",
            "createDate": "2026-12-14",
            "currency": "RUB",
            "rrdId": 3139879245882,
            "nmId": 705217586,
            "srid": "eBl.rfe6eedfbe7704d08a3e76f7299932b3c.0.0",
            "sellerOperName": "Доставка",
            "saleDt": "2026-12-13T06:55:39Z",
            "rrDate": "2026-12-13",
            "retailAmount": "0",
            "acquiringFee": "0",
            "vw": "0",
            "vwNds": "0",
            "ppvzReward": "0",
            "forPay": "0",
            "deliveryService": "54.4"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Entries.Should().HaveCount(2);
        AssertEntry(result, "3139879245882", FinanceEntryKind.Component, FinanceEntryType.Logistics, 54.4m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3139879245882", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 54.4m, FinanceEntryDirection.Expense);
        result.Entries.Should().OnlyContain(e => e.ExternalLineId == "eBl.rfe6eedfbe7704d08a3e76f7299932b3c.0.0");
        result.Entries.Should().OnlyContain(e => e.DocumentDate == new DateOnly(2026, 12, 13));
    }

    [Fact]
    public void Map_StorageOperation_ProducesPeriodExpense()
    {
        string json = """
        [
          {
            "reportId": 897771968,
            "dateFrom": "2026-11-02",
            "dateTo": "2026-11-08",
            "createDate": "2026-11-09",
            "currency": "RUB",
            "rrdId": 3137942088537,
            "nmId": 0,
            "srid": "a8f10fc48bc195201884ee12ef48ef343632164a",
            "sellerOperName": "Хранение",
            "saleDt": "2026-11-07T21:00:00Z",
            "rrDate": "2026-11-08",
            "retailAmount": "0",
            "acquiringFee": "0",
            "vw": "0",
            "vwNds": "0",
            "ppvzReward": "0",
            "forPay": "0",
            "deliveryService": "0",
            "paidStorage": "135.42"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Entries.Should().BeEmpty();
        result.PeriodExpenses.Should().ContainSingle();

        ChannelPeriodExpenseSnapshot expense = result.PeriodExpenses[0];
        expense.Source.Should().Be(FinanceEntrySource.WbReport);
        expense.ReportInstanceKey.Should().Be("897771968:2026-11-09");
        expense.ExternalEntryId.Should().Be("3137942088537");
        expense.CategoryCode.Should().Be(FinanceExpenseCategoryCodes.Storage);
        expense.Amount.Should().Be(135.42m);
        expense.Direction.Should().Be(FinanceEntryDirection.Expense);
        expense.Currency.Should().Be("RUB");
        expense.DocumentDate.Should().Be(new DateOnly(2026, 11, 8));
        expense.PeriodFrom.Should().Be(new DateOnly(2026, 11, 8));
        expense.PeriodTo.Should().Be(new DateOnly(2026, 11, 8));
    }

    [Fact]
    public void Map_WbPromotionWithholding_ProducesAdvertisingPeriodExpense()
    {
        string json = """
        [
          {
            "reportId": 946181790,
            "dateFrom": "2026-12-21",
            "dateTo": "2026-12-27",
            "createDate": "2026-12-28",
            "currency": "RUB",
            "rrdId": 3141030526906,
            "nmId": 0,
            "srid": "21d5c5caf4fed7e6775d005eff3098b695e0733e",
            "sellerOperName": "Удержание",
            "saleDt": "2026-12-27T16:34:10Z",
            "rrDate": "2026-12-27",
            "paidStorage": "0",
            "bonusTypeName": "Оказание услуг «WB Продвижение», документ №329437130",
            "deduction": "14439"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Entries.Should().BeEmpty();
        result.PeriodExpenses.Should().ContainSingle();

        ChannelPeriodExpenseSnapshot expense = result.PeriodExpenses[0];
        expense.Source.Should().Be(FinanceEntrySource.WbReport);
        expense.ReportInstanceKey.Should().Be("946181790:2026-12-28");
        expense.ExternalEntryId.Should().Be("3141030526906");
        expense.CategoryCode.Should().Be(FinanceExpenseCategoryCodes.Advertising);
        expense.Amount.Should().Be(14439m);
        expense.Direction.Should().Be(FinanceEntryDirection.Expense);
        expense.Currency.Should().Be("RUB");
        expense.DocumentDate.Should().Be(new DateOnly(2026, 12, 27));
        expense.PeriodFrom.Should().Be(new DateOnly(2026, 12, 27));
        expense.PeriodTo.Should().Be(new DateOnly(2026, 12, 27));
    }

    [Fact]
    public void Map_NonPromotionWithholding_IsSkipped()
    {
        string json = """
        [
          {
            "reportId": 946181790,
            "createDate": "2026-12-28",
            "currency": "RUB",
            "rrdId": 1,
            "sellerOperName": "Удержание",
            "rrDate": "2026-12-27",
            "bonusTypeName": "Оказание услуг «Джем», документ №1",
            "deduction": "500"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.PeriodExpenses.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(1);
    }

    [Fact]
    public void Fields_RequestTheSellerPriceAndTheCommissionRate()
    {
        WildberriesFinanceMapper.Fields.Should().Contain("retailPriceWithDisc");
        WildberriesFinanceMapper.Fields.Should().Contain("commissionPercent");
        WildberriesFinanceMapper.Fields.Should().Contain("paidStorage");
        WildberriesFinanceMapper.Fields.Should().Contain("bonusTypeName");
        WildberriesFinanceMapper.Fields.Should().Contain("deduction");
    }

    [Fact]
    public void Map_SaleWithoutCommissionRate_KeepsTheReportedComposite()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 12, "nmId": 5, "srid": "srid-1", "sellerOperName": "Продажа",
            "rrDate": "2026-08-01", "retailAmount": "204", "retailPriceWithDisc": "340",
            "acquiringFee": "8.16", "vw": "-21.0991803278688525", "vwNds": "-4.64", "ppvzReward": "7.041",
            "forPay": "214.54", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SplitFallbacks.Should().Be(1);
        AssertEntry(result, "12", FinanceEntryKind.Component, FinanceEntryType.Sale, 204m, FinanceEntryDirection.Income);
        AssertEntry(result, "12", FinanceEntryKind.Component, FinanceEntryType.Commission, 18.6981803278688525m, FinanceEntryDirection.Income);
        result.Entries.Should().NotContain(e => e.Type == FinanceEntryType.Compensation);
    }

    [Fact]
    public void Map_SplitThatDoesNotReproduceThePayout_IsRejectedAndCounted()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 13, "nmId": 5, "srid": "srid-1", "sellerOperName": "Продажа",
            "rrDate": "2026-08-01", "retailAmount": "204", "retailPriceWithDisc": "340",
            "commissionPercent": 34.5, "acquiringFee": "8.16", "vw": "-21.0991803278688525",
            "vwNds": "-4.64", "ppvzReward": "7.041", "forPay": "100", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SplitFallbacks.Should().Be(1);
        AssertEntry(result, "13", FinanceEntryKind.Component, FinanceEntryType.Commission, 18.6981803278688525m, FinanceEntryDirection.Income);
        result.Entries.Should().NotContain(e => e.Type == FinanceEntryType.Compensation);
    }

    [Fact]
    public void Map_NegativeSaleWithSellerPrice_ReversesEveryComponent()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 14, "nmId": 5, "srid": "srid-1", "sellerOperName": "Продажа",
            "rrDate": "2026-08-01", "retailAmount": "-204", "retailPriceWithDisc": "-340",
            "commissionPercent": 34.5, "acquiringFee": "8.16", "vw": "-21.0991803278688525",
            "vwNds": "-4.64", "ppvzReward": "7.041", "forPay": "-214.54", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.Reversals.Should().Be(1);
        result.Diagnostics.SplitFallbacks.Should().Be(0);

        AssertEntry(result, "14", FinanceEntryKind.Component, FinanceEntryType.Sale, 204m, FinanceEntryDirection.Expense);
        AssertEntry(result, "14", FinanceEntryKind.Component, FinanceEntryType.Compensation, 136m, FinanceEntryDirection.Expense);
        AssertEntry(result, "14", FinanceEntryKind.Component, FinanceEntryType.Commission, 117.3m, FinanceEntryDirection.Income);
        AssertEntry(result, "14", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 8.16m, FinanceEntryDirection.Income);
        AssertEntry(result, "14", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 214.54m, FinanceEntryDirection.Expense);

        decimal netRevenue = result.Entries
            .Where(e => e.Kind == FinanceEntryKind.Component)
            .Sum(e => e.Direction == FinanceEntryDirection.Income ? e.Amount : -e.Amount);

        netRevenue.Should().Be(-214.54m);
    }

    [Fact]
    public void Map_ReturnRow_MirrorsTheSaleItReverses()
    {
        string json = """
        [
          {
            "reportId": 806538296, "dateFrom": "2026-08-03", "dateTo": "2026-08-09",
            "createDate": "2026-08-10", "currency": "RUB", "rrdId": 3132248693513,
            "nmId": 1119407553, "srid": "eBC.ra85fcc0ac12b4a539a118c6706c410f7.0.0",
            "sellerOperName": "Возврат", "saleDt": "2026-08-08T14:58:52Z", "rrDate": "2026-08-08",
            "retailAmount": "481", "retailPriceWithDisc": "602", "commissionPercent": 38.5,
            "acquiringFee": "19.24", "vw": "80.8729508196721311", "vwNds": "17.79",
            "ppvzReward": "12.105", "forPay": "350.99", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.Returns.Should().Be(1);
        result.Diagnostics.Reversals.Should().Be(1);
        result.Diagnostics.SplitFallbacks.Should().Be(0);

        // The buyer paid 481 of the seller's price 602 and Wildberries financed the 121 difference;
        // the commission is 38.5 % of 602. The return takes that payout back: 481 + 121 - 231.77 -
        // 19.24 = 350.99, the same figure the row reports as forPay, so every component flips.
        AssertEntry(result, "3132248693513", FinanceEntryKind.Component, FinanceEntryType.Sale, 481m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3132248693513", FinanceEntryKind.Component, FinanceEntryType.Compensation, 121m, FinanceEntryDirection.Expense);
        AssertEntry(result, "3132248693513", FinanceEntryKind.Component, FinanceEntryType.Commission, 231.77m, FinanceEntryDirection.Income);
        AssertEntry(result, "3132248693513", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 19.24m, FinanceEntryDirection.Income);
        AssertEntry(result, "3132248693513", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 350.99m, FinanceEntryDirection.Expense);

        decimal netRevenue = result.Entries
            .Where(e => e.Kind == FinanceEntryKind.Component)
            .Sum(e => e.Direction == FinanceEntryDirection.Income ? e.Amount : -e.Amount);

        decimal controlTotal = result.Entries
            .Where(e => e.Kind == FinanceEntryKind.ControlTotal)
            .Sum(e => e.Direction == FinanceEntryDirection.Income ? e.Amount : -e.Amount);

        netRevenue.Should().Be(-350.99m);
        controlTotal.Should().Be(-350.99m);
    }

    [Fact]
    public void Map_ReturnWithoutCommissionRate_KeepsTheReportedCompositeAndFlipsItsDirection()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-10", "dateFrom": "2026-08-03", "dateTo": "2026-08-09",
            "currency": "RUB", "rrdId": 15, "nmId": 5, "srid": "srid-1", "sellerOperName": "Возврат",
            "rrDate": "2026-08-08", "retailAmount": "204", "retailPriceWithDisc": "340",
            "acquiringFee": "8.16", "vw": "21.0991803278688525", "vwNds": "4.64",
            "ppvzReward": "-7.041", "forPay": "214.54", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.Returns.Should().Be(1);
        result.Diagnostics.SplitFallbacks.Should().Be(1);

        AssertEntry(result, "15", FinanceEntryKind.Component, FinanceEntryType.Sale, 204m, FinanceEntryDirection.Expense);
        AssertEntry(result, "15", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 8.16m, FinanceEntryDirection.Income);
        AssertEntry(result, "15", FinanceEntryKind.Component, FinanceEntryType.Commission, 18.6981803278688525m, FinanceEntryDirection.Income);
        AssertEntry(result, "15", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 214.54m, FinanceEntryDirection.Expense);
        result.Entries.Should().NotContain(e => e.Type == FinanceEntryType.Compensation);
    }

    [Fact]
    public void Map_RrDateWinsEvenWhenSaleDateFallsOnAnotherCalendarDay()
    {
        string json = """
        [
          {
            "reportId": 1,
            "dateFrom": "2026-07-27",
            "dateTo": "2026-08-02",
            "createDate": "2026-08-03",
            "currency": "RUB",
            "rrdId": 10,
            "nmId": 5,
            "srid": "srid-1",
            "sellerOperName": "Продажа",
            "saleDt": "2026-07-31T22:30:00Z",
            "rrDate": "2026-08-01",
            "retailAmount": "100",
            "acquiringFee": "0",
            "vw": "0",
            "vwNds": "0",
            "ppvzReward": "0",
            "forPay": "100",
            "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().OnlyContain(e => e.DocumentDate == new DateOnly(2026, 8, 1));
        result.Diagnostics.RowsWithoutRrDate.Should().Be(0);
    }

    [Fact]
    public void Map_MissingRrDate_FallsBackToSaleDateAndCountsIt()
    {
        string json = """
        [
          {
            "reportId": 1,
            "dateFrom": "2026-07-27",
            "dateTo": "2026-08-02",
            "createDate": "2026-08-03",
            "currency": "RUB",
            "rrdId": 10,
            "nmId": 5,
            "srid": "srid-1",
            "sellerOperName": "Продажа",
            "saleDt": "2026-08-02T10:00:00Z",
            "rrDate": "",
            "retailAmount": "100",
            "acquiringFee": "0",
            "vw": "0",
            "vwNds": "0",
            "ppvzReward": "0",
            "forPay": "100",
            "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().OnlyContain(e => e.DocumentDate == new DateOnly(2026, 8, 2));
        result.Diagnostics.RowsWithoutRrDate.Should().Be(1);
    }

    [Fact]
    public void Map_OutOfScopeOperationsAndRowsWithoutSrid_AreCounted()
    {
        string json = """
        [
          { "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02", "currency": "RUB", "rrdId": 1, "nmId": 5, "srid": "s1", "sellerOperName": "Возмещение за выдачу и возврат товаров на ПВЗ", "rrDate": "2026-08-01", "retailAmount": "10" },
          { "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02", "currency": "RUB", "rrdId": 2, "nmId": 5, "srid": "", "sellerOperName": "Продажа", "rrDate": "2026-08-01", "retailAmount": "10" }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(1);
        result.Diagnostics.RowsWithoutSrid.Should().Be(1);
    }

    [Fact]
    public void Map_PenaltyRow_ProducesPenaltyComponent()
    {
        string json = """
        [
          {
            "reportId": 946181790,
            "dateFrom": "2026-12-21",
            "dateTo": "2026-12-27",
            "createDate": "2026-12-28",
            "currency": "RUB",
            "rrdId": 3141030526983,
            "nmId": 1804929311,
            "srid": "WH_RO_SRN_MW.bf7168e6164c47a9abd011ce3e6437a1",
            "sellerOperName": "Штраф",
            "saleDt": "2026-12-22T21:00:00Z",
            "rrDate": "2026-12-22",
            "penalty": "7509",
            "bonusTypeName": "Штраф МП. Невыполненный заказ (отправка товара отличного от заявленного)"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Entries.Should().ContainSingle();

        ChannelFinanceEntrySnapshot entry = result.Entries[0];
        entry.Source.Should().Be(FinanceEntrySource.WbReport);
        entry.ReportInstanceKey.Should().Be("946181790:2026-12-28");
        entry.ExternalEntryId.Should().Be("3141030526983");
        entry.ExternalLineId.Should().Be("WH_RO_SRN_MW.bf7168e6164c47a9abd011ce3e6437a1");
        entry.ExternalProductId.Should().Be("1804929311");
        entry.Kind.Should().Be(FinanceEntryKind.Component);
        entry.Type.Should().Be(FinanceEntryType.Penalty);
        entry.Amount.Should().Be(7509m);
        entry.Direction.Should().Be(FinanceEntryDirection.Expense);
        entry.Currency.Should().Be("RUB");
        entry.DocumentDate.Should().Be(new DateOnly(2026, 12, 22));
        entry.PeriodFrom.Should().Be(new DateOnly(2026, 12, 21));
        entry.PeriodTo.Should().Be(new DateOnly(2026, 12, 27));
    }

    [Fact]
    public void Map_NegativePenalty_IsAnIncomeReversal()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 20, "nmId": 5, "srid": "srid-1", "sellerOperName": "Штраф",
            "rrDate": "2026-08-01", "penalty": "-100"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().ContainSingle();
        result.Entries[0].Type.Should().Be(FinanceEntryType.Penalty);
        result.Entries[0].Amount.Should().Be(100m);
        result.Entries[0].Direction.Should().Be(FinanceEntryDirection.Income);
    }

    [Fact]
    public void Map_PenaltyWithoutAmount_IsNotEmitted()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 21, "nmId": 5, "srid": "srid-1", "sellerOperName": "Штраф",
            "rrDate": "2026-08-01"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(0);
    }

    [Fact]
    public void Map_PenaltyWithoutSrid_IsEmittedAsSuspenseAndCounted()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 22, "nmId": 5, "srid": "", "sellerOperName": "Штраф",
            "rrDate": "2026-08-01", "penalty": "100"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().ContainSingle();
        ChannelFinanceEntrySnapshot entry = result.Entries[0];
        entry.Type.Should().Be(FinanceEntryType.Penalty);
        entry.ExternalLineId.Should().BeNull();
        entry.ExternalOrderId.Should().BeNull();
        entry.ExternalProductId.Should().Be("5");
        entry.Amount.Should().Be(100m);
        entry.Direction.Should().Be(FinanceEntryDirection.Expense);
        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.RowsWithoutSrid.Should().Be(0);
        result.Diagnostics.PenaltiesWithoutIdentity.Should().Be(1);
        result.Diagnostics.PenaltiesWithoutIdentityAmount.Should().Be(100m);
    }

    [Fact]
    public void Map_PenaltyWithoutSridAndNmId_HasNoProductIdentity()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 23, "nmId": 0, "srid": "", "sellerOperName": "Штраф",
            "rrDate": "2026-08-01", "penalty": "100"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().ContainSingle();
        result.Entries[0].ExternalLineId.Should().BeNull();
        result.Entries[0].ExternalProductId.Should().Be(string.Empty);
        result.Diagnostics.PenaltiesWithoutIdentity.Should().Be(1);
    }

    [Fact]
    public void Map_ZeroAmounts_AreNotEmitted()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 10, "nmId": 5, "srid": "srid-1", "sellerOperName": "Продажа",
            "rrDate": "2026-08-01", "retailAmount": "0", "acquiringFee": "0", "vw": "0", "vwNds": "0",
            "ppvzReward": "0", "forPay": "0", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Entries.Should().BeEmpty();
    }

    [Fact]
    public void Map_NegativeSale_EmitsAFullReversalAndCountsIt()
    {
        string json = """
        [
          {
            "reportId": 1, "createDate": "2026-08-03", "dateFrom": "2026-07-27", "dateTo": "2026-08-02",
            "currency": "RUB", "rrdId": 10, "nmId": 5, "srid": "srid-1", "sellerOperName": "Продажа",
            "rrDate": "2026-08-01", "retailAmount": "-204", "acquiringFee": "8.16", "vw": "-21.0991803278688525",
            "vwNds": "-4.64", "ppvzReward": "7.041", "forPay": "-214.54", "deliveryService": "0"
          }
        ]
        """;

        WildberriesFinanceMappingResult result = Map(json);

        result.Diagnostics.Reversals.Should().Be(1);

        AssertEntry(result, "10", FinanceEntryKind.Component, FinanceEntryType.Sale, 204m, FinanceEntryDirection.Expense);
        AssertEntry(result, "10", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 8.16m, FinanceEntryDirection.Expense);
        AssertEntry(result, "10", FinanceEntryKind.Component, FinanceEntryType.Commission, 18.6981803278688525m, FinanceEntryDirection.Income);
        AssertEntry(result, "10", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 214.54m, FinanceEntryDirection.Expense);
    }

    private static void AssertEntry(
        WildberriesFinanceMappingResult result,
        string externalEntryId,
        FinanceEntryKind kind,
        FinanceEntryType type,
        decimal amount,
        FinanceEntryDirection direction)
    {
        ChannelFinanceEntrySnapshot entry = result.Entries
            .Should().ContainSingle(e =>
                e.ExternalEntryId == externalEntryId && e.Kind == kind && e.Type == type)
            .Subject;

        entry.Amount.Should().Be(amount);
        entry.Direction.Should().Be(direction);
    }

    private static WildberriesFinanceMappingResult Map(string json)
    {
        List<WildberriesFinanceReportRow> rows =
            JsonSerializer.Deserialize<List<WildberriesFinanceReportRow>>(json)!;

        return WildberriesFinanceMapper.Map(rows);
    }
}
