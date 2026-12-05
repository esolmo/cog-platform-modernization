using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace Cog.ServiceDefaults.Diagnostics;

/// <summary>
/// One place to report that copying a record into another service failed (review finding #20,
/// phase 0). Until those copies are gone, a failed copy means the two services disagree, so it
/// must be visible: a counter for dashboards/alerts and a log line with a fixed event id that log
/// queries can match on (<see cref="FailedEventId"/>).
/// </summary>
public static class ProvisioningTelemetry
{
    public const string MeterName = "Cog.Provisioning";

    /// <summary>Event id 9200 "ProvisioningFailed": alert on it in the log pipeline.</summary>
    public static readonly EventId FailedEventId = new(9200, "ProvisioningFailed");

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Failures = Meter.CreateCounter<long>(
        "cog.provisioning.failures",
        unit: "{failure}",
        description: "Records that could not be copied into another service.");

    /// <param name="target">The service that should have received the copy, e.g. "betting-service".</param>
    /// <param name="entity">What was being copied, e.g. "agent".</param>
    /// <param name="identity">Which record (login name).</param>
    /// <param name="reason">Short reason: an HTTP status code, "unreachable", or an error code.</param>
    public static void ReportFailure(
        ILogger logger, string target, string entity, string identity, string reason, string? detail = null,
        Exception? exception = null)
    {
        Failures.Add(1,
            new KeyValuePair<string, object?>("target", target),
            new KeyValuePair<string, object?>("entity", entity),
            new KeyValuePair<string, object?>("reason", reason));

        logger.LogError(FailedEventId, exception,
            "Provisioning {Entity} {Identity} into {Target} failed ({Reason}); the services now disagree until it is retried. {Detail}",
            entity, identity, target, reason, detail);
    }
}
