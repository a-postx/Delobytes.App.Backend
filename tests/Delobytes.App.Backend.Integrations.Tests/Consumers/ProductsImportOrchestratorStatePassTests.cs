using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Events;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Products;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Consumers;

/// <summary>
/// Covers the state pass that precedes the content walk: a channel client implementing
/// <see cref="IProductStateSource"/> yields state batches before any card batch, the pass cursor is
/// checkpointed page by page, and the state batches are included in the run's terminal total so
/// the aggregator waits for them before full-set reconciliation.
/// </summary>
public class ProductsImportOrchestratorStatePassTests
{
    private readonly Mock<IJobRunRepository> _jobRunRepo = new();
    private readonly Mock<IJobCheckpointRepository> _jobCheckpointRepo = new();
    private readonly Mock<IChannelApiClientFactory> _clientFactory = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly Mock<ILogger<ProductsImportOrchestrator>> _logger = new();
    private readonly JobRunExecutionContext _executionContext = new();

    [Fact]
    public async Task ProcessAsync_StateAwareClient_PublishesStateBatchesBeforeContentAndCountsThemInTotal()
    {
        List<string> order = new List<string>();

        FakeStateChannelClient client = new FakeStateChannelClient
        {
            StateHandler = (scope, _) =>
            {
                order.Add($"state:{scope}");
                return StateResponse(new List<ChannelProductState>
                {
                    new ChannelProductState
                    {
                        ExternalProductId = scope == ProductStateScope.Archived ? "1" : "2",
                        Status = scope == ProductStateScope.Archived
                            ? ChannelProductStatus.Archived
                            : ChannelProductStatus.Active,
                        ExternalStatus = scope == ProductStateScope.Archived ? "ARCHIVED" : "ALL",
                    },
                });
            },
            CardHandler = _ =>
            {
                order.Add("content");
                return CardResponse(new List<ChannelProductCard>
                {
                    new ChannelProductCard
                    {
                        ExternalProductId = "3",
                        Name = "Card",
                        ChannelCode = "ozon",
                    },
                });
            },
        };

        JobRun jobRun = await RunAsync(client, order);

        order.Should().Equal(
            "state:Archived",
            "publish:state",
            "state:All",
            "publish:state",
            "content",
            "publish:content");

        _stateEvents.Select(e => e.States.Single().Status)
            .Should().Equal(ChannelProductStatus.Archived, ChannelProductStatus.Active);
        _cardEvents.Should().ContainSingle();
        _cardEvents[0].IsLastBatch.Should().BeTrue();
        _cardEvents[0].TotalBatches.Should().Be(3, "two state batches plus one content batch");
        jobRun.Status.Should().Be(JobStatus.Running);
    }

    [Fact]
    public async Task ProcessAsync_StatePassWithPages_CheckpointsCursorAndPassIndexBeforeNextPage()
    {
        FakeStateChannelClient client = new FakeStateChannelClient
        {
            StateHandler = (scope, cursor) =>
            {
                if (scope == ProductStateScope.Archived && cursor == null)
                {
                    return StateResponse(
                        new List<ChannelProductState>
                        {
                            new ChannelProductState
                            {
                                ExternalProductId = "1",
                                Status = ChannelProductStatus.Archived,
                                ExternalStatus = "ARCHIVED",
                            },
                        },
                        nextCursor: new ProductCardsCursor { Token = "archived-page-2" });
                }

                if (scope == ProductStateScope.Archived)
                {
                    return StateResponse(
                        new List<ChannelProductState>
                        {
                            new ChannelProductState
                            {
                                ExternalProductId = "2",
                                Status = ChannelProductStatus.Archived,
                                ExternalStatus = "ARCHIVED",
                            },
                        });
                }

                return StateResponse(new List<ChannelProductState>());
            },
            CardHandler = _ => CardResponse(new List<ChannelProductCard>()),
        };

        List<string> checkpoints = new List<string>();
        await RunAsync(client, new List<string>(), checkpoints);

        client.StateCalls.Should().Equal(
            (ProductStateScope.Archived, null),
            (ProductStateScope.Archived, "archived-page-2"),
            (ProductStateScope.All, null));

        using JsonDocument first = JsonDocument.Parse(checkpoints[0]);
        first.RootElement.GetProperty("StatePassIndex").GetInt32().Should().Be(0);
        first.RootElement.GetProperty("StateCursor").GetProperty("Token").GetString().Should().Be("archived-page-2");

        using JsonDocument archivedDone = JsonDocument.Parse(checkpoints[1]);
        archivedDone.RootElement.GetProperty("StatePassIndex").GetInt32().Should().Be(1);
        archivedDone.RootElement.GetProperty("StateCursor").ValueKind.Should().Be(JsonValueKind.Null);

        using JsonDocument allDone = JsonDocument.Parse(checkpoints[2]);
        allDone.RootElement.GetProperty("StatePassIndex").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task ProcessAsync_StateFailure_FailsTheRunWithoutPublishingContent()
    {
        FakeStateChannelClient client = new FakeStateChannelClient
        {
            StateHandler = (_, _) => new ApiResponse<ProductStatesData>
            {
                IsSuccess = false,
                StatusCode = 500,
                ErrorMessage = "state API is down",
                Timestamp = DateTimeOffset.UtcNow,
                Data = new ProductStatesData(),
            },
            CardHandler = _ => CardResponse(new List<ChannelProductCard>()),
        };

        JobRun jobRun = await RunAsync(client, new List<string>());

        jobRun.Status.Should().Be(JobStatus.Failed);
        jobRun.Error.Should().Be("state API is down");
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<ProductBatchImportRequestedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private readonly List<ProductStateBatchRequestedEvent> _stateEvents = new();
    private readonly List<ProductBatchImportRequestedEvent> _cardEvents = new();

    private async Task<JobRun> RunAsync(
        FakeStateChannelClient client,
        List<string> order,
        List<string>? checkpoints = null)
    {
        SystemChannelTemplate template = new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = "ozon",
            DisplayName = "Ozon",
            ApiBaseUrl = "https://api-seller.ozon.ru",
            ApiVersion = "v1",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        Connection connection = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = "Test Ozon",
            ApiKey = "test-key",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            SystemChannelTemplate = template,
        };

        JobRun jobRun = new JobRun
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.OzonProductsImport,
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
            Connection = connection,
        };

        _jobRunRepo.Setup(r => r.GetByIdWithConnectionAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);
        _jobRunRepo.Setup(r => r.UpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _jobRunRepo.Setup(r => r.GetStatusAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(JobStatus.Running);

        _jobCheckpointRepo.Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((JobCheckpoint?)null);
        _jobCheckpointRepo.Setup(r => r.UpsertAsync(It.IsAny<JobCheckpoint>(), It.IsAny<CancellationToken>()))
            .Callback<JobCheckpoint, CancellationToken>((checkpoint, _) => checkpoints?.Add(checkpoint.Payload))
            .Returns(Task.CompletedTask);

        _clientFactory.Setup(f => f.Create(template)).Returns(client);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ProductStateBatchRequestedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ProductStateBatchRequestedEvent, CancellationToken>((e, _) =>
            {
                _stateEvents.Add(e);
                order.Add("publish:state");
            })
            .Returns(Task.CompletedTask);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ProductBatchImportRequestedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ProductBatchImportRequestedEvent, CancellationToken>((e, _) =>
            {
                _cardEvents.Add(e);
                order.Add("publish:content");
            })
            .Returns(Task.CompletedTask);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ProductsImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        ProductsImportOrchestrator orchestrator = new ProductsImportOrchestrator(
            _jobRunRepo.Object,
            _jobCheckpointRepo.Object,
            _clientFactory.Object,
            _eventPublisher.Object,
            _executionContext,
            new FixedTuningResolver(50, 50),
            _logger.Object,
            TimeProvider.System,
            AuthorizationFailureHandlerTestFactory.Create());

        await orchestrator.ProcessAsync(
            new ProductsImportRequestedEvent { JobRunId = jobRun.Id, ConnectionId = connection.Id },
            CancellationToken.None);

        return jobRun;
    }

    private static ApiResponse<ProductStatesData> StateResponse(
        List<ChannelProductState> states,
        ProductCardsCursor? nextCursor = null)
    {
        return new ApiResponse<ProductStatesData>
        {
            IsSuccess = true,
            StatusCode = 200,
            Timestamp = DateTimeOffset.UtcNow,
            Data = new ProductStatesData
            {
                States = states,
                NextCursor = nextCursor,
                TotalCount = states.Count,
            },
        };
    }

    private static ApiResponse<ProductCardsData> CardResponse(List<ChannelProductCard> cards)
    {
        return new ApiResponse<ProductCardsData>
        {
            IsSuccess = true,
            StatusCode = 200,
            Timestamp = DateTimeOffset.UtcNow,
            Data = new ProductCardsData
            {
                Cards = cards,
                NextCursor = null,
                TotalCount = cards.Count,
            },
        };
    }

    private sealed class FixedTuningResolver : IProductsImportTuningResolver
    {
        private readonly ProductsImportTuning _tuning;

        public FixedTuningResolver(int pageSize, int batchSize)
        {
            _tuning = new ProductsImportTuning(pageSize, batchSize);
        }

        public ProductsImportTuning Resolve(string channelCode)
        {
            return _tuning;
        }
    }

    private sealed class FakeStateChannelClient : IChannelApiClient, IProductStateSource
    {
        public string ChannelCode => "ozon";

        public IReadOnlyList<ProductStateScope> StateScopes { get; } = new[]
        {
            ProductStateScope.Archived,
            ProductStateScope.All,
        };

        public List<(ProductStateScope Scope, string? Cursor)> StateCalls { get; } =
            new List<(ProductStateScope Scope, string? Cursor)>();

        public Func<ProductStateScope, ProductCardsCursor?, ApiResponse<ProductStatesData>> StateHandler { get; init; } =
            (_, _) => StateResponse(new List<ChannelProductState>());

        public Func<ProductCardsCursor?, ApiResponse<ProductCardsData>> CardHandler { get; init; } =
            _ => CardResponse(new List<ChannelProductCard>());

        public Task<AccountInfo?> GetAccountInfoAsync(
            Guid? connectionId,
            string apiKey,
            string? apiSecret,
            Dictionary<string, string>? settings,
            CancellationToken ct)
        {
            return Task.FromResult<AccountInfo?>(null);
        }

        public Task<ApiResponse<ProductCardsData>> GetProductCardsAsync(
            Guid connectionId,
            ProductCardsCursor? cursor,
            int limit,
            CancellationToken ct)
        {
            return Task.FromResult(CardHandler(cursor));
        }

        public Task<ApiResponse<ProductStatesData>> GetProductStatesAsync(
            Guid connectionId,
            ProductStateScope scope,
            ProductCardsCursor? cursor,
            int limit,
            CancellationToken ct)
        {
            StateCalls.Add((scope, cursor?.Token));
            return Task.FromResult(StateHandler(scope, cursor));
        }
    }
}
