using System;
using System.Reflection;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.TestModule.Api;

/// <summary>
/// Extra module used by composition tests; registered only through <c>Modules:Additional</c>.
/// </summary>
public sealed class TestModuleModule : ModuleBase
{
    /// <inheritdoc/>
    public override string Name => "TestModule";

    /// <inheritdoc/>
    public override Assembly HandlerAssembly => typeof(TestModuleModule).Assembly;

    /// <inheritdoc/>
    public override void AddApi(IServiceCollection services)
    {
    }

    /// <inheritdoc/>
    public override void AddInfrastructure(IServiceCollection services, ModuleContext context)
    {
        string connectionString = context.Configuration.GetValue<string>("TestModule:ConnectionString")
            ?? throw new InvalidOperationException("TestModule connection string is not configured.");

        services.AddModuleDbContext<TestModuleDbContext>((_, options) => options.UseSqlite(connectionString));
    }
}
