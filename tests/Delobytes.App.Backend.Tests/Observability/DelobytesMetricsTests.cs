using System.Diagnostics.Metrics;
using Delobytes.App.Backend.Contracts.Observability;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Observability;

public class DelobytesMetricsTests
{
    [Fact]
    public void RecordJobFinished_EmitsCounterAndDurationWithTags()
    {
        List<Measurement> measurements = new List<Measurement>();
        using MeterListener listener = CreateListener(measurements);

        DelobytesMetrics.RecordJobFinished("WbOrdersImport", "Success", TimeSpan.FromSeconds(2.5));

        measurements.Should().Contain(m =>
            m.Instrument == "delobytes.jobs.finished"
            && m.Value == 1
            && m.Tags["job.type"] == "WbOrdersImport"
            && m.Tags["status"] == "Success");
        measurements.Should().Contain(m =>
            m.Instrument == "delobytes.import.duration"
            && m.Value == 2.5
            && m.Tags["job.type"] == "WbOrdersImport"
            && m.Tags["status"] == "Success");
    }

    [Fact]
    public void RecordEmailAndChannelMetrics_EmitLowCardinalityTags()
    {
        List<Measurement> measurements = new List<Measurement>();
        using MeterListener listener = CreateListener(measurements);

        DelobytesMetrics.RecordEmailProcessed("EmailConfirmation", "sent");
        DelobytesMetrics.RecordChannelRequestFailed("wildberries", 429);

        measurements.Should().Contain(m =>
            m.Instrument == "delobytes.emails.processed"
            && m.Tags["purpose"] == "EmailConfirmation"
            && m.Tags["outcome"] == "sent");
        measurements.Should().Contain(m =>
            m.Instrument == "delobytes.channel.requests.failed"
            && m.Tags["channel"] == "wildberries"
            && m.Tags["http.status"] == "429");
    }

    [Fact]
    public void ReportEmailOutboxPending_EmitsGaugeValue()
    {
        List<Measurement> measurements = new List<Measurement>();
        using MeterListener listener = CreateListener(measurements);

        DelobytesMetrics.ReportEmailOutboxPending(7);
        listener.RecordObservableInstruments();

        measurements.Should().Contain(m =>
            m.Instrument == "delobytes.email.outbox.pending" && m.Value == 7);
    }

    private static MeterListener CreateListener(List<Measurement> measurements)
    {
        MeterListener listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == DelobytesMetrics.MeterName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            Capture(measurements, instrument.Name, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            Capture(measurements, instrument.Name, value, tags));
        listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) =>
            Capture(measurements, instrument.Name, value, tags));
        listener.Start();

        return listener;
    }

    private static void Capture(
        List<Measurement> measurements,
        string instrument,
        double value,
        ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        Dictionary<string, string?> tagValues = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (KeyValuePair<string, object?> tag in tags)
        {
            tagValues[tag.Key] = tag.Value?.ToString();
        }

        measurements.Add(new Measurement(instrument, value, tagValues));
    }

    private sealed record Measurement(string Instrument, double Value, Dictionary<string, string?> Tags);
}
