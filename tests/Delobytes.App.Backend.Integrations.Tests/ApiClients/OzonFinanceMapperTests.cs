using System.Text.Json;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon.Dtos;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

/// <summary>
/// Tests for the Ozon accruals mapper. The fixture is a live response: it pins the sign convention
/// (Ozon reports charges as negative), the attribution keys and the rule that a multi-SKU posting
/// has no control total.
/// </summary>
public class OzonFinanceMapperTests
{
    private const string FixtureB = """
    {
      "accruals": [
        {
          "accrual_id": 69844499507,
          "date": "2026-11-16",
          "total_amount": { "amount": "-3.34", "currency": "RUB" },
          "unit_number": "14512295-0639",
          "accrued_category": "ITEM",
          "posting": null,
          "item_fees": {
            "fees": [
              { "sku": 5022694666, "fees": [ { "type_id": 1, "accrued": { "amount": "-3.34", "currency": "RUB" } } ], "quantity": 1 }
            ]
          },
          "non_item_fee": null,
          "container_fees": null
        },
        {
          "accrual_id": 69845968786,
          "date": "2026-11-16",
          "total_amount": { "amount": "-8.21", "currency": "RUB" },
          "unit_number": "41527690-0483",
          "accrued_category": "ITEM",
          "posting": null,
          "item_fees": {
            "fees": [
              { "sku": 5289788252, "fees": [ { "type_id": 1, "accrued": { "amount": "-8.21", "currency": "RUB" } } ], "quantity": 1 }
            ]
          },
          "non_item_fee": null,
          "container_fees": null
        },
        {
          "accrual_id": 69847746662,
          "date": "2026-11-16",
          "total_amount": { "amount": "-88", "currency": "RUB" },
          "unit_number": "37333414-0335-1",
          "accrued_category": "POSTING",
          "posting": {
            "delivery_schema": "Fbo",
            "products": [
              {
                "sku": 1418684813,
                "delivery": {
                  "total_accrued": { "amount": "-88", "currency": "RUB" },
                  "services": [ { "type_id": 32, "accrued": { "amount": "-88", "currency": "RUB" } } ]
                },
                "commission": null,
                "quantity": 1
              }
            ]
          },
          "item_fees": null,
          "non_item_fee": null,
          "container_fees": null
        },
        {
          "accrual_id": 69855196839,
          "date": "2026-11-16",
          "total_amount": { "amount": "601.22", "currency": "RUB" },
          "unit_number": "74691613-0254-1",
          "accrued_category": "POSTING",
          "posting": {
            "delivery_schema": "Fbo",
            "products": [
              {
                "sku": 1761926884,
                "delivery": {
                  "total_accrued": { "amount": "-159.1", "currency": "RUB" },
                  "services": [
                    { "type_id": 32, "accrued": { "amount": "-152", "currency": "RUB" } },
                    { "type_id": 29, "accrued": { "amount": "-7.1", "currency": "RUB" } }
                  ]
                },
                "commission": {
                  "seller_price": { "amount": "1584", "currency": "RUB" },
                  "sale_price": { "amount": "920.38", "currency": "RUB" },
                  "sale_commission": { "amount": "-823.68", "currency": "RUB" },
                  "commission": { "amount": "-823.68", "currency": "RUB" },
                  "commission_ratio": "value:\"0.520000\"",
                  "sale_amount": { "amount": "1584", "currency": "RUB" },
                  "coinvestment": { "amount": "9.2", "currency": "RUB" },
                  "bonus": { "amount": "654.42", "currency": "RUB" }
                },
                "quantity": 1
              }
            ]
          },
          "item_fees": null,
          "non_item_fee": null,
          "container_fees": null
        }
      ],
      "last_id": ""
    }
    """;

    [Fact]
    public void Map_FixtureB_ProducesTheExpectedEntries()
    {
        OzonFinanceMappingResult result = Map(FixtureB);

        result.Entries.Should().HaveCount(11);
        result.Entries.Should().OnlyContain(e => e.Source == FinanceEntrySource.OzonAccrual);
        result.Entries.Should().OnlyContain(e => e.ReportInstanceKey == string.Empty);
        result.Entries.Should().OnlyContain(e => e.Currency == "RUB");
        result.Entries.Should().OnlyContain(e => e.DocumentDate == new DateOnly(2026, 11, 16));
        result.Entries.Should().OnlyContain(e => e.PeriodFrom == new DateOnly(2026, 11, 16));
        result.Entries.Should().OnlyContain(e => e.PeriodTo == new DateOnly(2026, 11, 16));

        AssertEntry(result, "69844499507", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 3.34m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69844499507", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 3.34m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69845968786", FinanceEntryKind.Component, FinanceEntryType.Acquiring, 8.21m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69845968786", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 8.21m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69847746662", FinanceEntryKind.Component, FinanceEntryType.Logistics, 88m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69847746662", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 88m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69855196839", FinanceEntryKind.Component, FinanceEntryType.Sale, 920.38m, FinanceEntryDirection.Income);
        AssertEntry(result, "69855196839", FinanceEntryKind.Component, FinanceEntryType.Compensation, 663.62m, FinanceEntryDirection.Income);
        AssertEntry(result, "69855196839", FinanceEntryKind.Component, FinanceEntryType.Commission, 823.68m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69855196839", FinanceEntryKind.Component, FinanceEntryType.Logistics, 159.1m, FinanceEntryDirection.Expense);
        AssertEntry(result, "69855196839", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 601.22m, FinanceEntryDirection.Income);

        // The identity holds on the sample: 920.38 + 663.62 - 823.68 - 159.1 = 601.22.
        result.Diagnostics.SaleAmountMismatches.Should().Be(0);
    }

    [Fact]
    public void Map_ItemAccrual_CarriesTheUnitAsItsLineIdentifier()
    {
        // Arrange: an ITEM accrual names only the unit, the same identity a POSTING accrual puts in
        // its line slot. Written into the order slot instead, it can never reach the order line that
        // the posting was projected from.
        OzonFinanceMappingResult result = Map(FixtureB);

        // Act
        List<ChannelFinanceEntrySnapshot> itemEntries = result.Entries
            .Where(e => e.ExternalEntryId == "69844499507")
            .ToList();

        // Assert
        itemEntries.Should().HaveCount(2);
        itemEntries.Should().OnlyContain(e => e.ExternalLineId == "14512295-0639");
        itemEntries.Should().OnlyContain(e => e.ExternalOrderId == null);
        itemEntries.Should().OnlyContain(e => e.ExternalProductId == "5022694666");
    }

    [Fact]
    public void Map_MultiSkuPosting_EmitsNoControlTotalAndSumsDuplicatePairs()
    {
        string json = """
        {
          "accruals": [
            {
              "accrual_id": 1, "date": "2026-11-16", "total_amount": { "amount": "500", "currency": "RUB" },
              "unit_number": "posting-1", "accrued_category": "POSTING",
              "posting": { "products": [
                { "sku": 1, "commission": { "sale_price": { "amount": "300", "currency": "RUB" }, "commission": { "amount": "-30", "currency": "RUB" } } },
                { "sku": 2, "commission": { "sale_price": { "amount": "200", "currency": "RUB" }, "commission": { "amount": "-20", "currency": "RUB" } } },
                { "sku": 1, "commission": { "sale_price": { "amount": "300", "currency": "RUB" }, "commission": { "amount": "-30", "currency": "RUB" } } }
              ] },
              "item_fees": null
            }
          ],
          "last_id": ""
        }
        """;

        OzonFinanceMappingResult result = Map(json);

        result.Entries.Should().NotContain(e => e.Kind == FinanceEntryKind.ControlTotal);
        result.Diagnostics.AccrualsWithoutControlTotal.Should().Be(1);

        result.Entries.Where(e => e.ExternalProductId == "1" && e.Type == FinanceEntryType.Sale)
            .Should().ContainSingle().Which.Amount.Should().Be(600m);
    }

    [Fact]
    public void Map_NegativeSalePrice_EmitsAFullReversalWithControlTotal()
    {
        string json = """
        {
          "accruals": [
            {
              "accrual_id": 7, "date": "2026-11-16", "total_amount": { "amount": "-100", "currency": "RUB" },
              "unit_number": "posting-7", "accrued_category": "POSTING",
              "posting": { "products": [
                { "sku": 5, "commission": { "sale_price": { "amount": "-500", "currency": "RUB" }, "commission": { "amount": "-50", "currency": "RUB" }, "bonus": { "amount": "100", "currency": "RUB" } }, "delivery": { "total_accrued": { "amount": "-10", "currency": "RUB" } } }
              ] },
              "item_fees": null
            }
          ],
          "last_id": ""
        }
        """;

        OzonFinanceMappingResult result = Map(json);

        result.Diagnostics.Reversals.Should().Be(1);

        AssertEntry(result, "7", FinanceEntryKind.Component, FinanceEntryType.Sale, 500m, FinanceEntryDirection.Expense);
        AssertEntry(result, "7", FinanceEntryKind.Component, FinanceEntryType.Commission, 50m, FinanceEntryDirection.Income);
        AssertEntry(result, "7", FinanceEntryKind.Component, FinanceEntryType.Logistics, 10m, FinanceEntryDirection.Income);
        AssertEntry(result, "7", FinanceEntryKind.ControlTotal, FinanceEntryType.Payout, 100m, FinanceEntryDirection.Expense);
    }

    [Fact]
    public void Map_SkippedCategoriesAndFeeTypes_AreCounted()
    {
        string json = """
        {
          "accruals": [
            { "accrual_id": 1, "date": "2026-11-16", "total_amount": { "amount": "1", "currency": "RUB" }, "unit_number": "u1", "accrued_category": "STORAGE" },
            { "accrual_id": 2, "date": "2026-11-16", "total_amount": { "amount": "1", "currency": "RUB" }, "unit_number": "u2", "accrued_category": "ITEM",
              "item_fees": { "fees": [ { "sku": 9, "fees": [ { "type_id": 2, "accrued": { "amount": "-5", "currency": "RUB" } } ] } ] } }
          ],
          "last_id": ""
        }
        """;

        OzonFinanceMappingResult result = Map(json);

        result.Entries.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(2);
    }

    [Fact]
    public void Map_ZeroCommissionWithSaleCommission_UsesTheFallbackAndCountsIt()
    {
        string json = """
        {
          "accruals": [
            {
              "accrual_id": 3, "date": "2026-11-16", "total_amount": { "amount": "100", "currency": "RUB" },
              "unit_number": "posting-3", "accrued_category": "POSTING",
              "posting": { "products": [
                { "sku": 5, "commission": { "sale_price": { "amount": "200", "currency": "RUB" }, "commission": { "amount": "0", "currency": "RUB" }, "sale_commission": { "amount": "-100", "currency": "RUB" } } }
              ] },
              "item_fees": null
            }
          ],
          "last_id": ""
        }
        """;

        OzonFinanceMappingResult result = Map(json);

        result.Diagnostics.CommissionFallbacks.Should().Be(1);
        AssertEntry(result, "3", FinanceEntryKind.Component, FinanceEntryType.Commission, 100m, FinanceEntryDirection.Expense);
    }

    [Theory]
    [InlineData(46)]
    [InlineData(60)]
    [InlineData(78)]
    [InlineData(79)]
    [InlineData(102)]
    public void Map_StorageNonItemFee_ProducesPeriodExpense(int typeId)
    {
        OzonFinanceMappingResult result = Map(NonItemJson(54000586962, typeId, "-105.9", "-105.9"));

        result.Entries.Should().BeEmpty();
        result.PeriodExpenses.Should().ContainSingle();
        ChannelPeriodExpenseSnapshot expense = result.PeriodExpenses[0];
        expense.Source.Should().Be(FinanceEntrySource.OzonAccrual);
        expense.ReportInstanceKey.Should().Be("ozon");
        expense.ExternalEntryId.Should().Be("54000586962");
        expense.CategoryCode.Should().Be(FinanceExpenseCategoryCodes.Storage);
        expense.Amount.Should().Be(105.9m);
        expense.Direction.Should().Be(FinanceEntryDirection.Expense);
        expense.Currency.Should().Be("RUB");
        expense.DocumentDate.Should().Be(new DateOnly(2026, 6, 16));
        expense.PeriodFrom.Should().Be(new DateOnly(2026, 6, 16));
        expense.PeriodTo.Should().Be(new DateOnly(2026, 6, 16));
        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.TotalAmountMismatches.Should().Be(0);
        result.AmountMismatches.Should().BeEmpty();
    }

    [Fact]
    public void Map_PayPerClickNonItemFee_ProducesAdvertisingPeriodExpenseWithCampaign()
    {
        OzonFinanceMappingResult result = Map(
            NonItemJson(73795820501, 41, "-288.46", "-288.46", unitNumber: "49136715"));

        result.Entries.Should().BeEmpty();
        result.PeriodExpenses.Should().ContainSingle();
        ChannelPeriodExpenseSnapshot expense = result.PeriodExpenses[0];
        expense.Source.Should().Be(FinanceEntrySource.OzonAccrual);
        expense.ReportInstanceKey.Should().Be("ozon");
        expense.ExternalEntryId.Should().Be("73795820501");
        expense.UnitNumber.Should().Be("49136715");
        expense.CategoryCode.Should().Be(FinanceExpenseCategoryCodes.Advertising);
        expense.Amount.Should().Be(288.46m);
        expense.Direction.Should().Be(FinanceEntryDirection.Expense);
        expense.Currency.Should().Be("RUB");
        expense.DocumentDate.Should().Be(new DateOnly(2026, 6, 16));
        expense.PeriodFrom.Should().Be(new DateOnly(2026, 6, 16));
        expense.PeriodTo.Should().Be(new DateOnly(2026, 6, 16));
        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.TotalAmountMismatches.Should().Be(0);
    }

    [Fact]
    public void Map_PositiveStorageNonItemFee_IsIncome()
    {
        OzonFinanceMappingResult result = Map(NonItemJson(54000586962, 46, "105.9", "105.9"));

        result.PeriodExpenses.Should().ContainSingle();
        ChannelPeriodExpenseSnapshot expense = result.PeriodExpenses[0];
        expense.Amount.Should().Be(105.9m);
        expense.Direction.Should().Be(FinanceEntryDirection.Income);
    }

    [Fact]
    public void Map_ZeroStorageNonItemFee_IsSkipped()
    {
        OzonFinanceMappingResult result = Map(NonItemJson(54000586962, 46, "0", "0"));

        result.Entries.Should().BeEmpty();
        result.PeriodExpenses.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.TotalAmountMismatches.Should().Be(0);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(89)]
    [InlineData(90)]
    [InlineData(91)]
    [InlineData(92)]
    [InlineData(93)]
    [InlineData(94)]
    [InlineData(139)]
    public void Map_PenaltyNonItemFee_ProducesPenaltyComponent(int typeId)
    {
        OzonFinanceMappingResult result = Map(
            NonItemJson(70577072531, typeId, "-72", "-72", unitNumber: "0121801442-0316-5"));

        result.PeriodExpenses.Should().BeEmpty();
        result.Entries.Should().ContainSingle();

        ChannelFinanceEntrySnapshot entry = result.Entries[0];
        entry.Source.Should().Be(FinanceEntrySource.OzonAccrual);
        entry.ReportInstanceKey.Should().Be(string.Empty);
        entry.ExternalEntryId.Should().Be("70577072531");
        entry.ExternalLineId.Should().Be("0121801442-0316-5");
        entry.ExternalOrderId.Should().BeNull();
        entry.ExternalProductId.Should().Be(string.Empty);
        entry.Kind.Should().Be(FinanceEntryKind.Component);
        entry.Type.Should().Be(FinanceEntryType.Penalty);
        entry.Amount.Should().Be(72m);
        entry.Direction.Should().Be(FinanceEntryDirection.Expense);
        entry.Currency.Should().Be("RUB");
        entry.DocumentDate.Should().Be(new DateOnly(2026, 6, 16));
        entry.PeriodFrom.Should().Be(new DateOnly(2026, 6, 16));
        entry.PeriodTo.Should().Be(new DateOnly(2026, 6, 16));
        result.Diagnostics.SkippedOperations.Should().Be(0);
        result.Diagnostics.TotalAmountMismatches.Should().Be(0);
    }

    [Fact]
    public void Map_PenaltyWithoutUnitNumber_StillProducesComponentWithoutLineIdentity()
    {
        OzonFinanceMappingResult result = Map(NonItemJson(70577072532, 139, "-72", "-72"));

        result.Entries.Should().ContainSingle();
        result.Entries[0].ExternalLineId.Should().BeNull();
        result.Entries[0].ExternalProductId.Should().Be(string.Empty);
        result.Entries[0].Type.Should().Be(FinanceEntryType.Penalty);
        result.Diagnostics.PenaltiesWithoutIdentity.Should().Be(1);
        result.Diagnostics.PenaltiesWithoutIdentityAmount.Should().Be(72m);
    }

    [Fact]
    public void Map_PositivePenaltyNonItemFee_IsIncome()
    {
        OzonFinanceMappingResult result = Map(
            NonItemJson(70577072531, 92, "36.9", "36.9", unitNumber: "05056976-0358-1"));

        result.Entries.Should().ContainSingle();
        result.Entries[0].Amount.Should().Be(36.9m);
        result.Entries[0].Direction.Should().Be(FinanceEntryDirection.Income);
    }

    [Fact]
    public void Map_PenaltyAmountMismatch_UsesTotalAmountAndRecordsMismatch()
    {
        OzonFinanceMappingResult result = Map(
            NonItemJson(70577072531, 139, "-72", "-70", unitNumber: "0121801442-0316-5"));

        result.Entries.Should().ContainSingle();
        result.Entries[0].Amount.Should().Be(72m);
        result.Diagnostics.TotalAmountMismatches.Should().Be(1);
        OzonAmountMismatch mismatch = result.AmountMismatches.Should().ContainSingle().Subject;
        mismatch.AccrualId.Should().Be(70577072531);
        mismatch.TypeId.Should().Be(139);
        mismatch.TotalAmount.Should().Be(-72m);
        mismatch.FeeAmount.Should().Be(-70m);
    }

    [Fact]
    public void Map_UnsupportedNonItemType_IsSkipped()
    {
        OzonFinanceMappingResult result = Map(NonItemJson(54000586962, 47, "-105.9", "-105.9"));

        result.PeriodExpenses.Should().BeEmpty();
        result.Diagnostics.SkippedOperations.Should().Be(1);
    }

    [Fact]
    public void Map_StorageNonItemFeeAmountMismatch_UsesTotalAmountAndRecordsMismatch()
    {
        OzonFinanceMappingResult result = Map(NonItemJson(54000586962, 46, "-105.9", "-100"));

        result.PeriodExpenses.Should().ContainSingle();
        result.PeriodExpenses[0].Amount.Should().Be(105.9m);
        result.Diagnostics.TotalAmountMismatches.Should().Be(1);

        OzonAmountMismatch mismatch = result.AmountMismatches.Should().ContainSingle().Subject;
        mismatch.AccrualId.Should().Be(54000586962);
        mismatch.TypeId.Should().Be(46);
        mismatch.TotalAmount.Should().Be(-105.9m);
        mismatch.FeeAmount.Should().Be(-100m);
    }

    private static string NonItemJson(
        long accrualId,
        int typeId,
        string totalAmount,
        string feeAmount,
        string? unitNumber = null)
    {
        string unitNumberJson = unitNumber == null ? "null" : $"\"{unitNumber}\"";

        return $$"""
        {
          "accruals": [
            {
              "accrual_id": {{accrualId}},
              "date": "2026-06-16",
              "total_amount": { "amount": "{{totalAmount}}", "currency": "RUB" },
              "unit_number": {{unitNumberJson}},
              "accrued_category": "NON_ITEM",
              "non_item_fee": {
                "type_id": {{typeId}},
                "accrued": { "amount": "{{feeAmount}}", "currency": "RUB" }
              }
            }
          ],
          "last_id": ""
        }
        """;
    }

    private static void AssertEntry(
        OzonFinanceMappingResult result,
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

    private static OzonFinanceMappingResult Map(string json)
    {
        OzonAccrualsResponse response = JsonSerializer.Deserialize<OzonAccrualsResponse>(json)!;

        return OzonFinanceMapper.Map(response.Accruals ?? new List<OzonAccrual>());
    }
}
