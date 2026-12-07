using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Microsoft.Extensions.Logging;
using Moq;

namespace Delobytes.App.Backend.Integrations.Tests;

/// <summary>
/// Builds a <see cref="ConnectionAuthorizationFailureHandler"/> for orchestrator tests that never
/// exercise a credential rejection: the handler is injected but stays inert.
/// </summary>
internal static class AuthorizationFailureHandlerTestFactory
{
    public static ConnectionAuthorizationFailureHandler Create(
        IConnectionRepository? connections = null,
        IIntegrationAlertNotifier? alerts = null,
        TimeProvider? timeProvider = null)
    {
        return new ConnectionAuthorizationFailureHandler(
            connections ?? Mock.Of<IConnectionRepository>(),
            alerts ?? Mock.Of<IIntegrationAlertNotifier>(),
            timeProvider ?? TimeProvider.System,
            Mock.Of<ILogger<ConnectionAuthorizationFailureHandler>>());
    }
}
