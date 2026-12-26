using System.Diagnostics;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Tests.Infrastructure.Messaging;

/// <summary>
/// Verifies that MassTransit instrumentation propagates the publisher's trace context into
/// the consumer, so background job chains appear as one trace.
/// </summary>
public class MassTransitTracePropagationTests
{
    [Fact]
    public async Task Publish_ToConsumer_UsesSameTraceIdAndCreatesConsumerSpan()
    {
        using ActivitySource testSource = new ActivitySource("Delobytes.Tests.Trace");
        using ActivityListener listener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, testSource.Name, StringComparison.Ordinal)
                || source.Name.StartsWith("MassTransit", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        TaskCompletionSource<TraceObservation> received = new TaskCompletionSource<TraceObservation>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(new TraceObserver(received));
        services.AddMassTransit(bus =>
        {
            bus.AddConsumer<TraceConsumer>();
            bus.UsingInMemory((context, cfg) =>
            {
                cfg.ConfigureEndpoints(context);
            });
        });

        await using ServiceProvider provider = services.BuildServiceProvider();
        IBusControl bus = provider.GetRequiredService<IBusControl>();

        using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await bus.StartAsync(timeout.Token);

        try
        {
            using Activity? parent = testSource.StartActivity("publish-root");
            parent.Should().NotBeNull("the test root activity must be sampled");

            string parentTraceId = parent!.TraceId.ToString();
            string parentSpanId = parent.SpanId.ToString();

            using (IServiceScope scope = provider.CreateScope())
            {
                IPublishEndpoint publishEndpoint = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
                await publishEndpoint.Publish(new TraceProbeMessage { Value = "probe" }, timeout.Token);
            }

            TraceObservation observation = await received.Task.WaitAsync(timeout.Token);

            observation.TraceId.Should().Be(parentTraceId);
            observation.SpanId.Should().NotBeNullOrEmpty();
            observation.SpanId.Should().NotBe(parentSpanId);
            observation.SourceName.Should().StartWith("MassTransit");
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
        }
    }

    private sealed class TraceObserver
    {
        private readonly TaskCompletionSource<TraceObservation> _completion;

        public TraceObserver(TaskCompletionSource<TraceObservation> completion)
        {
            _completion = completion;
        }

        public void Record(TraceObservation observation)
        {
            _completion.TrySetResult(observation);
        }
    }

    private sealed class TraceConsumer : IConsumer<TraceProbeMessage>
    {
        private readonly TraceObserver _observer;

        public TraceConsumer(TraceObserver observer)
        {
            _observer = observer;
        }

        public Task Consume(ConsumeContext<TraceProbeMessage> context)
        {
            Activity? current = Activity.Current;

            _observer.Record(new TraceObservation(
                current?.TraceId.ToString(),
                current?.SpanId.ToString(),
                current?.OperationName,
                current?.Source.Name));

            return Task.CompletedTask;
        }
    }

    private sealed record TraceObservation(
        string? TraceId,
        string? SpanId,
        string? OperationName,
        string? SourceName);

    private sealed class TraceProbeMessage
    {
        public string Value { get; set; } = string.Empty;
    }
}
