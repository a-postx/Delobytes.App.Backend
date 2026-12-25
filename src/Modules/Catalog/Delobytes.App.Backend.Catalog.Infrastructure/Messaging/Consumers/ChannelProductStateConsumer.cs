using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using MassTransit;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;

/// <summary>
/// MassTransit adapter for <see cref="ChannelProductStateImporter"/>.
/// </summary>
public class ChannelProductStateConsumer : IConsumer<ProductStateBatchRequestedEvent>
{
    private readonly ChannelProductStateImporter _importer;

    /// <param name="importer">Application-service that applies the state batch.</param>
    public ChannelProductStateConsumer(ChannelProductStateImporter importer)
    {
        _importer = importer;
    }

    /// <inheritdoc/>
    public async Task Consume(ConsumeContext<ProductStateBatchRequestedEvent> context)
    {
        await _importer.ImportAsync(context.Message, context.CancellationToken);
    }
}
