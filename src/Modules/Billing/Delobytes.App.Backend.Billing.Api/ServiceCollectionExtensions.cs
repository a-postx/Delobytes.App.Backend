using Delobytes.App.Backend.Billing.Api.Filters;
using Delobytes.App.Backend.Billing.Application.Queries;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Delobytes.App.Backend.Billing.Api;

/// <summary>
/// Registers Billing's presentation-layer services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Billing Api.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddBillingApi(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(GetTenantPlanQuery).Assembly);
        services.AddScoped<BackOfficeApiKeyFilter>();

        services.Configure<SwaggerGenOptions>(options =>
        {
            string xmlPath = Path.ChangeExtension(typeof(ServiceCollectionExtensions).Assembly.Location, ".xml");

            if (File.Exists(xmlPath))
            {
                options.IncludeXmlComments(xmlPath);
            }
        });

        return services;
    }
}
