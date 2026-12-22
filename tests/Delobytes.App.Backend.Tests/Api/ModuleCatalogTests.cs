using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Delobytes.App.Backend.Composition;
using Delobytes.App.Backend.Contracts.Modules;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// Covers module contract validation, deterministic ordering and the Modules configuration keys.
/// </summary>
public sealed class ModuleCatalogTests
{
    [Fact]
    public void ValidateAndOrder_DuplicateModuleId_ThrowsNamingTheId()
    {
        IModule[] modules =
        {
            new FakeModule("Duplicate", "First"),
            new FakeModule("Duplicate", "Second"),
        };

        Action act = () => ModuleCatalog.ValidateAndOrder(modules);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Duplicate module id 'Duplicate'*");
    }

    [Fact]
    public void ValidateAndOrder_UnknownDependency_ThrowsNamingBothModules()
    {
        IModule[] modules =
        {
            new FakeModule("Consumer", "Consumer", dependencies: new[] { "Missing" }),
        };

        Action act = () => ModuleCatalog.ValidateAndOrder(modules);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Module 'Consumer' depends on unknown module 'Missing'*");
    }

    [Fact]
    public void ValidateAndOrder_DependencyCycle_ThrowsNamingTheCycle()
    {
        IModule[] modules =
        {
            new FakeModule("A", "A", dependencies: new[] { "B" }),
            new FakeModule("B", "B", dependencies: new[] { "A" }),
        };

        Action act = () => ModuleCatalog.ValidateAndOrder(modules);

        act.Should().Throw<InvalidOperationException>()
            .Where(exception => exception.Message.Contains("cycle", StringComparison.OrdinalIgnoreCase)
                                && exception.Message.Contains("A", StringComparison.Ordinal)
                                && exception.Message.Contains("B", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateAndOrder_MinCoreApiVersionTooHigh_ThrowsNamingTheModule()
    {
        IModule[] modules =
        {
            new FakeModule("Future", "Future", minCoreApiVersion: CoreApiVersion.Current + 1),
        };

        Action act = () => ModuleCatalog.ValidateAndOrder(modules);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*Module 'Future' requires core API version {CoreApiVersion.Current + 1}*");
    }

    [Fact]
    public void ValidateAndOrder_SortsDependenciesBeforeDependents()
    {
        IModule[] modules =
        {
            new FakeModule("A", "A", dependencies: new[] { "B" }),
            new FakeModule("B", "B"),
            new FakeModule("C", "C"),
        };

        ModuleCatalog.ValidateAndOrder(modules)
            .Select(module => module.ModuleId)
            .Should().Equal("B", "A", "C");
    }

    [Fact]
    public void ResolveAssemblies_ModulesDisabled_IsSkipped()
    {
        IConfiguration configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Modules:Disabled:0"] = "Delobytes.App.Backend.Sales.Api",
        });

        IReadOnlyList<ModuleAssemblySource> sources = ModuleCatalog.ResolveAssemblies(
            new[]
            {
                "Delobytes.App.Backend.Catalog.Api",
                "Delobytes.App.Backend.Sales.Api",
            },
            configuration);

        sources.Select(source => source.AssemblyName)
            .Should().Equal("Delobytes.App.Backend.Catalog.Api");
    }

    [Fact]
    public void ResolveAssemblies_ModulesAdditional_IsAppendedAsConfigurationSource()
    {
        IConfiguration configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Modules:Additional:0"] = "Delobytes.App.Backend.Extra.Api",
        });

        IReadOnlyList<ModuleAssemblySource> sources = ModuleCatalog.ResolveAssemblies(
            new[] { "Delobytes.App.Backend.Catalog.Api" },
            configuration);

        sources.Select(source => source.AssemblyName)
            .Should().Equal("Delobytes.App.Backend.Catalog.Api", "Delobytes.App.Backend.Extra.Api");
        sources[0].Source.Should().Be(ModuleDiscoverySource.Convention);
        sources[1].Source.Should().Be(ModuleDiscoverySource.Configuration);
    }

    private static IConfiguration BuildConfiguration(Dictionary<string, string?> values)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    private sealed class FakeModule : ModuleBase
    {
        private readonly IReadOnlyList<string> _dependencies;
        private readonly string _moduleId;
        private readonly string _name;
        private readonly int _minCoreApiVersion;

        public FakeModule(
            string moduleId,
            string name,
            int minCoreApiVersion = CoreApiVersion.Current,
            IReadOnlyList<string>? dependencies = null)
        {
            _moduleId = moduleId;
            _name = name;
            _minCoreApiVersion = minCoreApiVersion;
            _dependencies = dependencies ?? Array.Empty<string>();
        }

        public override string ModuleId => _moduleId;

        public override string Name => _name;

        public override int MinCoreApiVersion => _minCoreApiVersion;

        public override IReadOnlyList<string> Dependencies => _dependencies;

        public override Assembly HandlerAssembly => typeof(FakeModule).Assembly;

        public override void AddApi(IServiceCollection services)
        {
        }

        public override void AddInfrastructure(IServiceCollection services, ModuleContext context)
        {
        }
    }
}
