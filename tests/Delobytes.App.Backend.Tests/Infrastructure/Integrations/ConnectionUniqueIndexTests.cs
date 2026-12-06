using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Integrations;

/// <summary>
/// Guards the database-level invariants behind the catalogue: a channel card equals a marketplace,
/// so a tenant has at most one live connection per channel and per template. The handler checks are
/// races — two concurrent connects both see no live row — so the guarantee has to be a filtered
/// unique index. "Live" means Active or still being provisioned.
/// </summary>
public class ConnectionUniqueIndexTests
{
    private const string ChannelIndexName = "IX_Connections_TenantId_ChannelId_Active";
    private const string TemplateIndexName = "IX_Connections_TenantId_SystemChannelTemplateId";
    private const string LiveFilter = "\"Status\" IN (0, 1)";

    [Fact]
    public void LiveConnectionPerChannel_IsUniqueAndFilteredByStatus()
    {
        using IntegrationsDbContext context = CreateContext();
        IEntityType entity = context.Model.FindEntityType(typeof(Connection))!;

        IIndex? index = entity.GetIndexes()
            .SingleOrDefault(candidate => candidate.GetDatabaseName() == ChannelIndexName);

        index.Should().NotBeNull();
        index!.IsUnique.Should().BeTrue();
        index.Properties.Select(property => property.Name).Should().Equal("TenantId", "ChannelId");
        index.GetFilter().Should().Be(LiveFilter);
    }

    [Fact]
    public void LiveConnectionPerTemplate_IsUniqueAndFilteredByStatus()
    {
        using IntegrationsDbContext context = CreateContext();
        IEntityType entity = context.Model.FindEntityType(typeof(Connection))!;

        IIndex? index = entity.GetIndexes()
            .SingleOrDefault(candidate => candidate.GetDatabaseName() == TemplateIndexName);

        index.Should().NotBeNull("one card per marketplace means one live connection per template");
        index!.IsUnique.Should().BeTrue();
        index.Properties.Select(property => property.Name)
            .Should().Equal("TenantId", "SystemChannelTemplateId");
        index.GetFilter().Should().Be(LiveFilter);
    }

    [Fact]
    public void ConnectionStatus_IsPersistedAndIsActiveIsDerived()
    {
        using IntegrationsDbContext context = CreateContext();
        IEntityType entity = context.Model.FindEntityType(typeof(Connection))!;

        entity.FindProperty(nameof(Connection.Status)).Should().NotBeNull();
        entity.FindProperty(nameof(Connection.IsActive))
            .Should()
            .BeNull("IsActive is a readability facade over Status, not a second column");
    }

    private static IntegrationsDbContext CreateContext()
    {
        DbContextOptions<IntegrationsDbContext> options = new DbContextOptionsBuilder<IntegrationsDbContext>()
            .UseNpgsql("Host=localhost;Database=integrations;Username=test;Password=test")
            .Options;

        Mock<ITenantContext> tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.TenantId).Returns(Guid.Parse("33333333-3333-3333-3333-333333333333"));

        return new IntegrationsDbContext(options, tenant.Object);
    }
}
