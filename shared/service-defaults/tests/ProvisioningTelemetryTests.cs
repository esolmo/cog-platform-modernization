using System.Diagnostics.Metrics;
using Cog.ServiceDefaults.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class ProvisioningTelemetryTests
{
    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, formatter(state, exception)));
    }

    [Fact]
    public void ReportFailure_CountsAndLogsWithFixedEventId()
    {
        var measurements = new List<(long Value, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == ProvisioningTelemetry.MeterName) l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            var dict = new Dictionary<string, object?>();
            foreach (var tag in tags) dict[tag.Key] = tag.Value;
            measurements.Add((value, dict));
        });
        listener.Start();
        var logger = new CapturingLogger();

        ProvisioningTelemetry.ReportFailure(logger, "betting-service", "agent", "sub01", "400", "parent not provisioned");

        measurements.Should().ContainSingle(m => (string?)m.Tags["target"] == "betting-service"
            && (string?)m.Tags["entity"] == "agent" && (string?)m.Tags["reason"] == "400" && m.Value == 1);
        logger.Entries.Should().ContainSingle();
        logger.Entries[0].Level.Should().Be(LogLevel.Error);
        logger.Entries[0].EventId.Should().Be(ProvisioningTelemetry.FailedEventId);
        logger.Entries[0].Message.Should().Contain("sub01").And.Contain("betting-service");
    }
}
