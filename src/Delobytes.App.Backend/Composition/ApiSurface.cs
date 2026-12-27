using System.Threading.RateLimiting;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Extensions;
using Microsoft.OpenApi.Models;

namespace Delobytes.App.Backend.Composition;

internal static class ApiSurface
{
    public static WebApplicationBuilder AddApiSurface(this WebApplicationBuilder builder)
    {
        builder.Services.AddControllers()
            .ConfigureApiBehaviorOptions(options =>
            {
                // Model binding rejects a request before any handler runs; without this the
                // client receives ValidationProblemDetails (400) while FluentValidation
                // answers ErrorResponse (422) for the same class of mistake.
                options.InvalidModelStateResponseFactory = context =>
                {
                    Dictionary<string, string[]> errors = context.ModelState
                        .Where(entry => entry.Value is { Errors.Count: > 0 })
                        .GroupBy(entry => ErrorFieldNames.ToCamelCase(entry.Key), StringComparer.Ordinal)
                        .ToDictionary(
                            group => group.Key,
                            group => group
                                .SelectMany(entry => entry.Value!.Errors)
                                .Select(error => string.IsNullOrEmpty(error.ErrorMessage)
                                    ? ErrorCodes.Common.ValidationFailed.DefaultMessage
                                    : error.ErrorMessage)
                                .ToArray(), StringComparer.Ordinal);

                    ErrorResponse body = ErrorResponse.FromCode(ErrorCodes.Common.ValidationFailed, errors: errors);

                    return new Microsoft.AspNetCore.Mvc.ObjectResult(body)
                    {
                        StatusCode = ErrorCodes.Common.ValidationFailed.Status,
                    };
                };
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
                options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            });

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.DescribeAllParametersInCamelCase();
            options.EnableAnnotations();

            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Delobytes App Backend API",
                Version = "v1",
                Description = "Delobytes e-commerce margin accounting system API",
            });

            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Authorization header using the Bearer scheme.",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey,
                Scheme = "Bearer"
            });

            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        });

        // Limits anonymous and session authentication traffic per client address: password
        // guessing on login, bulk sign-up on register, OAuth code replay on callbacks and ticket
        // exchange, refresh/logout bursts, and password change guessing. The email flows are
        // limited separately because a confirmation or reset link is a token guess surface of its
        // own. Behind a reverse proxy ForwardedHeadersSetup rewrites RemoteIpAddress from trusted
        // proxy headers before the rate limiter runs. Limits are configurable so HTTP tests can
        // exercise the endpoints without exhausting the bucket, while production keeps the defaults.
        IConfigurationSection rateLimits = builder.Configuration.GetSection("RateLimiting");
        int loginPermitLimit = rateLimits.GetValue("LoginPerMinute", 10);
        int registerPermitLimit = rateLimits.GetValue("RegisterPerMinute", 5);
        int oauthCallbackPermitLimit = rateLimits.GetValue("OAuthCallbackPerMinute", 10);
        int oauthAuthorizePermitLimit = rateLimits.GetValue("OAuthAuthorizePerMinute", 10);
        int oauthExchangePermitLimit = rateLimits.GetValue("OAuthExchangePerMinute", 10);
        int confirmEmailPermitLimit = rateLimits.GetValue("ConfirmEmailPerMinute", 10);
        int resendConfirmationPermitLimit = rateLimits.GetValue("ResendConfirmationPerMinute", 5);
        int forgotPasswordPermitLimit = rateLimits.GetValue("ForgotPasswordPerMinute", 5);
        int resetPasswordPermitLimit = rateLimits.GetValue("ResetPasswordPerMinute", 10);
        int refreshPermitLimit = rateLimits.GetValue("RefreshPerMinute", 30);
        int logoutPermitLimit = rateLimits.GetValue("LogoutPerMinute", 30);
        int changePasswordPermitLimit = rateLimits.GetValue("ChangePasswordPerMinute", 10);

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy("login", httpContext => PerClientAddress(httpContext, loginPermitLimit));

            options.AddPolicy("register", httpContext => PerClientAddress(httpContext, registerPermitLimit));

            options.AddPolicy("oauth-callback", httpContext => PerClientAddress(httpContext, oauthCallbackPermitLimit));

            options.AddPolicy("oauth-authorize", httpContext => PerClientAddress(httpContext, oauthAuthorizePermitLimit));

            options.AddPolicy("oauth-exchange", httpContext => PerClientAddress(httpContext, oauthExchangePermitLimit));

            options.AddPolicy("confirm-email", httpContext => PerClientAddress(httpContext, confirmEmailPermitLimit));

            options.AddPolicy("resend-confirmation", httpContext => PerClientAddress(httpContext, resendConfirmationPermitLimit));

            options.AddPolicy("forgot-password", httpContext => PerClientAddress(httpContext, forgotPasswordPermitLimit));

            options.AddPolicy("reset-password", httpContext => PerClientAddress(httpContext, resetPasswordPermitLimit));

            options.AddPolicy("refresh", httpContext => PerClientAddress(httpContext, refreshPermitLimit));

            options.AddPolicy("logout", httpContext => PerClientAddress(httpContext, logoutPermitLimit));

            options.AddPolicy(
                "change-password",
                httpContext => PerClientAddress(httpContext, changePasswordPermitLimit));
        });

        builder.Services.AddCustomCors(builder.Configuration);

        return builder;
    }

    private static RateLimitPartition<string> PerClientAddress(HttpContext httpContext, int permitLimit)
    {
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }
}
