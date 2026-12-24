using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// The unit suite can only inspect index metadata because EF InMemory does not enforce indexes and
/// SQLite does not support PostgreSQL filter expressions. These tests run the migration SQL on real
/// PostgreSQL and prove that the filtered unique indexes actually reject duplicates.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FilteredIndexTests : PostgresTestBase
{
    private static readonly string[] ExpectedIndexes =
    {
        "catalog.ix_channels_tenantid_systemchanneltemplateid_active",
        "catalog.ix_numberingschemes_tenantid_kind_default",
        "integrations.ix_connections_tenantid_channelid_active",
        "integrations.ix_connections_tenantid_systemchanneltemplateid",
        "notifications.ix_emailmessages_due",
    };

    public FilteredIndexTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task Migrations_CreateFilteredUniqueIndexes()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using NpgsqlCommand command = connection.CreateCommand();
        List<string> parameterNames = new();

        for (int index = 0; index < ExpectedIndexes.Length; index++)
        {
            string parameterName = "@p" + index;
            parameterNames.Add(parameterName);
            command.Parameters.AddWithValue(parameterName, ExpectedIndexes[index]);
        }

        command.CommandText = $"""
            SELECT lower(schemaname || '.' || indexname)
            FROM pg_indexes
            WHERE lower(schemaname || '.' || indexname) IN ({string.Join(", ", parameterNames)})
            """;

        List<string> existing = new();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            existing.Add(reader.GetString(0));
        }

        existing.Should().BeEquivalentTo(ExpectedIndexes);
    }

    [Fact]
    public async Task ActiveChannelIndex_RejectsSecondLiveChannel_AndAllowsInactiveAndCustom()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid templateId = Guid.NewGuid();

        await using (CatalogDbContext seed = PostgresContextFactory.Catalog(ConnectionString, tenantId))
        {
            seed.Channels.Add(NewChannel(tenantId, templateId, isActive: true, isCustom: false));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (CatalogDbContext duplicate = PostgresContextFactory.Catalog(ConnectionString, tenantId))
        {
            duplicate.Channels.Add(NewChannel(tenantId, templateId, isActive: true, isCustom: false));

            Func<Task> act = () => duplicate.SaveChangesAsync(cancellationToken);
            (await act.Should().ThrowAsync<DbUpdateException>())
                .Which.InnerException.Should().BeOfType<PostgresException>()
                .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        }

        await using (CatalogDbContext inactive = PostgresContextFactory.Catalog(ConnectionString, tenantId))
        {
            inactive.Channels.Add(NewChannel(tenantId, templateId, isActive: false, isCustom: false));
            await inactive.SaveChangesAsync(cancellationToken);
        }

        await using (CatalogDbContext custom = PostgresContextFactory.Catalog(ConnectionString, tenantId))
        {
            custom.Channels.Add(NewChannel(tenantId, templateId: null, isActive: true, isCustom: true));
            custom.Channels.Add(NewChannel(tenantId, templateId: null, isActive: true, isCustom: true));
            await custom.SaveChangesAsync(cancellationToken);
        }

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, tenantId);
        (await verify.Channels.CountAsync(cancellationToken)).Should().Be(4);
    }

    private static Channel NewChannel(Guid tenantId, Guid? templateId, bool isActive, bool isCustom)
    {
        return new Channel
        {
            Id = Guid.NewGuid(),
            SystemChannelTemplateId = templateId,
            Name = isCustom ? "Custom channel" : "Wildberries",
            Code = isCustom ? null : "wildberries",
            IsCustom = isCustom,
            IsActive = isActive,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
