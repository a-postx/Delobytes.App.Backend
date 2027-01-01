using System.Text.Json;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IOrderLineCostStore"/>.
/// </summary>
public class OrderLineCostStore : IOrderLineCostStore
{
    internal const string UpsertNewerSql = """
        INSERT INTO finance."OrderLineCosts" AS stored (
            "OrderLineId", "Status", "ProductId", "AsOfDate", "Quantity",
            "UnitMaterialCost", "UnitLogisticsCost", "UnitPackagingCost", "UnitLaborCost",
            "UnitDirectCost", "UnitTotalCost", "TotalCost", "IsComplete", "WarningTypes",
            "ResolvedAt", "CreatedAt", "UpdatedAt", "TenantId"
        )
        SELECT
            row."OrderLineId",
            row."Status",
            row."ProductId",
            row."AsOfDate",
            row."Quantity",
            row."UnitMaterialCost",
            row."UnitLogisticsCost",
            row."UnitPackagingCost",
            row."UnitLaborCost",
            row."UnitDirectCost",
            row."UnitTotalCost",
            row."TotalCost",
            row."IsComplete",
            ARRAY(SELECT jsonb_array_elements_text(COALESCE(row."WarningTypes", '[]'::jsonb))),
            row."ResolvedAt",
            row."CreatedAt",
            row."UpdatedAt",
            {1}::uuid
        FROM jsonb_to_recordset({0}::jsonb) AS row(
            "OrderLineId" uuid,
            "Status" character varying(32),
            "ProductId" uuid,
            "AsOfDate" date,
            "Quantity" integer,
            "UnitMaterialCost" numeric(18,6),
            "UnitLogisticsCost" numeric(18,6),
            "UnitPackagingCost" numeric(18,6),
            "UnitLaborCost" numeric(18,6),
            "UnitDirectCost" numeric(18,6),
            "UnitTotalCost" numeric(18,6),
            "TotalCost" numeric(18,6),
            "IsComplete" boolean,
            "WarningTypes" jsonb,
            "ResolvedAt" timestamp with time zone,
            "CreatedAt" timestamp with time zone,
            "UpdatedAt" timestamp with time zone
        )
        ON CONFLICT ("OrderLineId") DO UPDATE SET
            "Status" = EXCLUDED."Status",
            "ProductId" = EXCLUDED."ProductId",
            "AsOfDate" = EXCLUDED."AsOfDate",
            "Quantity" = EXCLUDED."Quantity",
            "UnitMaterialCost" = EXCLUDED."UnitMaterialCost",
            "UnitLogisticsCost" = EXCLUDED."UnitLogisticsCost",
            "UnitPackagingCost" = EXCLUDED."UnitPackagingCost",
            "UnitLaborCost" = EXCLUDED."UnitLaborCost",
            "UnitDirectCost" = EXCLUDED."UnitDirectCost",
            "UnitTotalCost" = EXCLUDED."UnitTotalCost",
            "TotalCost" = EXCLUDED."TotalCost",
            "IsComplete" = EXCLUDED."IsComplete",
            "WarningTypes" = EXCLUDED."WarningTypes",
            "ResolvedAt" = EXCLUDED."ResolvedAt",
            "UpdatedAt" = EXCLUDED."UpdatedAt"
        WHERE stored."ResolvedAt" < EXCLUDED."ResolvedAt"
          AND stored."TenantId" = EXCLUDED."TenantId"
        RETURNING "OrderLineId";
        """;

    private readonly FinanceDbContext _context;
    private readonly ITenantContext _tenantContext;

    /// <param name="context">Finance database context.</param>
    /// <param name="tenantContext">Tenant context used to reject writes without a tenant.</param>
    public OrderLineCostStore(FinanceDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OrderLineCost>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        if (orderLineIds.Count == 0)
        {
            return Array.Empty<OrderLineCost>();
        }

        List<Guid> ids = orderLineIds.ToList();

        return await _context.OrderLineCosts
            .AsNoTracking()
            .Where(c => ids.Contains(c.OrderLineId))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Guid>> UpsertNewerAsync(
        IReadOnlyCollection<OrderLineCost> costs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(costs);

        if (costs.Count == 0)
        {
            return Array.Empty<Guid>();
        }

        Guid? tenantId = _tenantContext.TenantId;

        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("Cannot store a cost without a resolved tenant.");
        }

        List<CostWriteRow> rows = DistinctNewest(costs).Select(CostWriteRow.From).ToList();
        string json = JsonSerializer.Serialize(rows);

        return await _context.Database
            .SqlQueryRaw<Guid>(UpsertNewerSql, json, tenantId.Value)
            .ToListAsync(cancellationToken);
    }

    private static List<OrderLineCost> DistinctNewest(IReadOnlyCollection<OrderLineCost> costs)
    {
        List<OrderLineCost> result = new(costs.Count);
        Dictionary<Guid, int> indexes = new(costs.Count);

        foreach (OrderLineCost cost in costs)
        {
            if (!indexes.TryGetValue(cost.OrderLineId, out int index))
            {
                indexes.Add(cost.OrderLineId, result.Count);
                result.Add(cost);
                continue;
            }

            if (cost.ResolvedAt > result[index].ResolvedAt)
            {
                result[index] = cost;
            }
        }

        return result;
    }

    private sealed class CostWriteRow
    {
        public Guid OrderLineId { get; init; }

        public string Status { get; init; } = string.Empty;

        public Guid? ProductId { get; init; }

        public DateOnly AsOfDate { get; init; }

        public int Quantity { get; init; }

        public decimal? UnitMaterialCost { get; init; }

        public decimal? UnitLogisticsCost { get; init; }

        public decimal? UnitPackagingCost { get; init; }

        public decimal? UnitLaborCost { get; init; }

        public decimal? UnitDirectCost { get; init; }

        public decimal? UnitTotalCost { get; init; }

        public decimal? TotalCost { get; init; }

        public bool IsComplete { get; init; }

        public string[] WarningTypes { get; init; } = Array.Empty<string>();

        public DateTimeOffset ResolvedAt { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset? UpdatedAt { get; init; }

        public static CostWriteRow From(OrderLineCost cost)
        {
            return new CostWriteRow
            {
                OrderLineId = cost.OrderLineId,
                Status = cost.Status.ToString(),
                ProductId = cost.ProductId,
                AsOfDate = cost.AsOfDate,
                Quantity = cost.Quantity,
                UnitMaterialCost = cost.UnitMaterialCost,
                UnitLogisticsCost = cost.UnitLogisticsCost,
                UnitPackagingCost = cost.UnitPackagingCost,
                UnitLaborCost = cost.UnitLaborCost,
                UnitDirectCost = cost.UnitDirectCost,
                UnitTotalCost = cost.UnitTotalCost,
                TotalCost = cost.TotalCost,
                IsComplete = cost.IsComplete,
                WarningTypes = cost.WarningTypes.ToArray(),
                ResolvedAt = cost.ResolvedAt,
                CreatedAt = cost.CreatedAt,
                UpdatedAt = cost.UpdatedAt,
            };
        }
    }
}
