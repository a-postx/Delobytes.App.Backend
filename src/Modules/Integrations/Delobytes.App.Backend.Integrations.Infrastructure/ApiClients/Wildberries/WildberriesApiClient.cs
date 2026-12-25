using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Wildberries marketplace API client. The class is the composition root of the Wildberries client:
/// it keeps the constructor the DI container and the tests already use, and hands every capability
/// its own collaborator over one shared <see cref="WildberriesRequestPipeline"/> and one
/// <see cref="WildberriesContext"/>. A capability that grows (reviews, supplies) becomes a sibling
/// client without touching this signature or the channel registration.
/// </summary>
public class WildberriesApiClient : IChannelApiClient, IProductsSource, IProductStateSource, IOrdersSource, IChannelApiClientTemplateBinder, IFinanceEntriesSource
{
    private readonly WildberriesContext _context;
    private readonly WildberriesAccountInfoClient _accountInfo;
    private readonly WildberriesProductsClient _products;
    private readonly WildberriesOrdersClient _orders;
    private readonly WildberriesFinanceClient _finance;

    /// <summary>
    /// Initializes a new instance of the <see cref="WildberriesApiClient"/> class.
    /// </summary>
    public WildberriesApiClient(
        HttpClient httpClient,
        IEndpointResolver endpointResolver,
        IConnectionResolver connectionResolver,
        [FromKeyedServices(ChannelCatalog.WildberriesCode)] IChannelRateLimiter rateLimiter,
        IOptions<WildberriesImportOptions> options,
        ILogger<WildberriesApiClient> logger,
        TimeProvider timeProvider)
    {
        _context = new WildberriesContext(endpointResolver);

        WildberriesRequestPipeline pipeline = new WildberriesRequestPipeline(
            httpClient,
            rateLimiter,
            logger,
            timeProvider);

        _accountInfo = new WildberriesAccountInfoClient(pipeline, _context, logger);
        _products = new WildberriesProductsClient(
            pipeline,
            _context,
            connectionResolver,
            options.Value,
            logger,
            timeProvider);
        _orders = new WildberriesOrdersClient(pipeline, _context, connectionResolver, options.Value, logger);
        _finance = new WildberriesFinanceClient(pipeline, _context, connectionResolver, options.Value, logger);
    }

    /// <inheritdoc/>
    public string ChannelCode => _context.RequireChannelCode();

    /// <summary>
    /// Base delay before retrying a response body that failed to deserialize. Exposed as a settable
    /// property on the facade so the container keeps a single unambiguous constructor; tests shorten
    /// it to keep retry assertions fast.
    /// </summary>
    internal TimeSpan DeserializationRetryDelay
    {
        get => _products.DeserializationRetryDelay;
        set => _products.DeserializationRetryDelay = value;
    }

    /// <summary>
    /// Binds this client instance to a system channel template.
    /// Both the template identity and the channel code are written here and nowhere else, so
    /// they cannot disagree.
    /// </summary>
    /// <param name="template">System channel template whose endpoints should be used.</param>
    public void SetTemplate(SystemChannelTemplate template)
    {
        _context.Bind(template);
    }

    /// <inheritdoc/>
    public Task<AccountInfo?> GetAccountInfoAsync(
        Guid? connectionId,
        string apiKey,
        string? apiSecret,
        Dictionary<string, string>? settings,
        CancellationToken ct)
    {
        return _accountInfo.GetAccountInfoAsync(connectionId, apiKey, apiSecret, settings, ct);
    }

    /// <inheritdoc/>
    public Task<ProductCardsPage> GetProductCardsAsync(
        Guid connectionId, ProductCardsPageRequest request, CancellationToken cancellationToken)
    {
        return _products.GetProductCardsAsync(connectionId, request, cancellationToken);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ProductStateScope> StateScopes => _products.StateScopes;

    /// <inheritdoc/>
    public Task<ApiResponse<ProductStatesData>> GetProductStatesAsync(
        Guid connectionId,
        ProductStateScope scope,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct)
    {
        return _products.GetProductStatesAsync(connectionId, scope, cursor, limit, ct);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<ProductCardsData>> GetProductCardsAsync(
        Guid connectionId,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct)
    {
        return _products.GetProductCardsAsync(connectionId, cursor, limit, ct);
    }

    /// <inheritdoc/>
    public Task<OrdersPage> GetOrdersAsync(Guid connectionId, OrdersRequest request, CancellationToken cancellationToken)
    {
        return _orders.GetOrdersAsync(connectionId, request, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FinanceEntriesPage> GetFinanceEntriesAsync(
        Guid connectionId,
        FinanceEntriesRequest request,
        CancellationToken cancellationToken)
    {
        return _finance.GetFinanceEntriesAsync(connectionId, request, cancellationToken);
    }
}
