using System.Globalization;
using Delobytes.App.Backend.Catalog.Domain.Calculation;

namespace Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;

/// <summary>
/// Renders domain cost warnings into user-facing messages.
/// </summary>
public static class CostWarningText
{
    /// <summary>
    /// Builds the human-readable description of <paramref name="warning"/>.
    /// </summary>
    /// <param name="warning">Warning produced by the cost calculation.</param>
    /// <returns>Message shown to the user.</returns>
    public static string Describe(CostWarning warning)
    {
        return warning.Reason switch
        {
            CostWarningReason.BomMissing => string.Format(
                CultureInfo.InvariantCulture,
                "Состав товара не определён на дату {0}.",
                warning.AsOfDate),
            CostWarningReason.BomQuantityInvalid => string.Format(
                CultureInfo.InvariantCulture,
                "Некорректное количество компонента {0}: {1}.",
                warning.ComponentName,
                warning.Quantity),
            CostWarningReason.ComponentPriceMissing => string.Format(
                CultureInfo.InvariantCulture,
                "Нет цены на компонент {0} на дату {1}.",
                warning.ComponentName,
                warning.AsOfDate),
            CostWarningReason.ComponentPriceQuantityInvalid => string.Format(
                CultureInfo.InvariantCulture,
                "Некорректное количество в цене компонента {0}: {1}.",
                warning.ComponentName,
                warning.Quantity),
            CostWarningReason.WorkRateMissing => string.Format(
                CultureInfo.InvariantCulture,
                "Норма выработки не задана на дату {0}.",
                warning.AsOfDate),
            CostWarningReason.WorkRateVersionMissing => string.Format(
                CultureInfo.InvariantCulture,
                "Ставка работы не найдена на дату {0}.",
                warning.AsOfDate),
            CostWarningReason.WorkRateQuantityInvalid => string.Format(
                CultureInfo.InvariantCulture,
                "Норма выработки равна нулю или отрицательна на дату {0}.",
                warning.AsOfDate),
            CostWarningReason.ConflictingCostBasis => string.Format(
                CultureInfo.InvariantCulture,
                "На дату {0} у товара одновременно заданы состав и единая себестоимость.",
                warning.AsOfDate),
            _ => throw new InvalidOperationException($"Unsupported cost warning reason {warning.Reason}."),
        };
    }
}
