using System.Net;
using System.Text;
using Cog.ServiceDefaults.Directory;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class AccountsDirectoryClientTests
{
    private const string CustomerJson = """
        {"id":7,"loginName":"player7","agentId":3,"status":"Active","canWager":true,
         "wagerLimits":{"maxStraight":500,"maxParlay":200,"maxParlayPayout":5000,"maxParlayLegs":8,
                        "maxTeaser":200,"maxIfBet":200,"minWager":5}}
        """;

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage DirectoryNotFound() =>
        new(HttpStatusCode.NotFound)
        {
            Content = new StringContent($$"""{"type":"{{DirectoryProblemTypes.NotFound}}","status":404}""",
                Encoding.UTF8, "application/problem+json")
        };

    private static (AccountsDirectoryClient Client, StubHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, AccountsDirectoryOptions? options = null,
        AccountsDirectoryRuntime? runtime = null, ILogger<AccountsDirectoryClient>? logger = null,
        HttpMessageHandler? handlerOverride = null)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handlerOverride ?? handler) { BaseAddress = new Uri("http://accounts.test/") };
        var cache = new MemoryCache(new MemoryCacheOptions());
        return (new AccountsDirectoryClient(http, cache, options ?? new AccountsDirectoryOptions(),
            runtime ?? new AccountsDirectoryRuntime(), logger ?? NullLogger<AccountsDirectoryClient>.Instance), handler);
    }

    private sealed class ListLogger : ILogger<AccountsDirectoryClient>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }

    /// <summary>Holds every request until released, to make concurrent callers overlap.</summary>
    private sealed class GateHandler(string json) : HttpMessageHandler
    {
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Release.Task;
            return Json(json);
        }
    }

    [Fact]
    public async Task GetCustomer_Found_ReadsAllFields()
    {
        var (client, handler) = Create(_ => Json(CustomerJson));

        var lookup = await client.GetCustomerAsync(7, default);

        lookup.Outcome.Should().Be(DirectoryOutcome.Found);
        lookup.Value!.LoginName.Should().Be("player7");
        lookup.Value.AgentId.Should().Be(3);
        lookup.Value.CanWager.Should().BeTrue();
        lookup.Value.WagerLimits!.MaxParlayLegs.Should().Be(8);
        lookup.Value.WagerLimits.MinWager.Should().Be(5m);
        handler.Paths.Should().Equal("/api/directory/customers/7");
    }

    [Fact]
    public async Task GetCustomer_SecondCall_IsServedFromCache()
    {
        var (client, handler) = Create(_ => Json(CustomerJson));

        await client.GetCustomerAsync(7, default);
        var second = await client.GetCustomerAsync(7, default);

        second.Outcome.Should().Be(DirectoryOutcome.Found);
        handler.Paths.Should().HaveCount(1);
    }

    [Fact]
    public async Task ZeroCacheDuration_AlwaysFetches()
    {
        var (client, handler) = Create(_ => Json(CustomerJson),
            new AccountsDirectoryOptions { CustomerCacheDuration = TimeSpan.Zero });

        await client.GetCustomerAsync(7, default);
        await client.GetCustomerAsync(7, default);

        handler.Paths.Should().HaveCount(2);
    }

    [Fact]
    public async Task NotFound_IsReportedAndNotCached()
    {
        var (client, handler) = Create(_ => DirectoryNotFound());

        (await client.GetCustomerAsync(9, default)).Outcome.Should().Be(DirectoryOutcome.NotFound);
        (await client.GetCustomerAsync(9, default)).Outcome.Should().Be(DirectoryOutcome.NotFound);

        handler.Paths.Should().HaveCount(2, "a customer created a moment later must be found");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ErrorStatus_IsUnavailable_NeverAGuess(HttpStatusCode status)
    {
        var (client, _) = Create(_ => new HttpResponseMessage(status));

        var lookup = await client.GetCustomerAsync(7, default);

        lookup.Outcome.Should().Be(DirectoryOutcome.Unavailable);
        lookup.Value.Should().BeNull();
    }

    [Fact]
    public async Task NetworkFailureOrGarbage_IsUnavailable()
    {
        var (down, _) = Create(_ => throw new HttpRequestException("refused"));
        (await down.GetAgentSubtreeAsync(1, default)).Outcome.Should().Be(DirectoryOutcome.Unavailable);

        var (garbled, _) = Create(_ => Json("not json"));
        (await garbled.GetAgentSubtreeAsync(1, default)).Outcome.Should().Be(DirectoryOutcome.Unavailable);
    }

    [Fact]
    public async Task Unavailable_IsNotCached()
    {
        var calls = 0;
        var (client, _) = Create(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json(CustomerJson));

        (await client.GetCustomerAsync(7, default)).Outcome.Should().Be(DirectoryOutcome.Unavailable);
        (await client.GetCustomerAsync(7, default)).Outcome.Should().Be(DirectoryOutcome.Found);
    }

    [Fact]
    public async Task GetCustomerByLogin_EscapesLoginAndCachesCaseInsensitively()
    {
        var (client, handler) = Create(_ => Json(CustomerJson));

        await client.GetCustomerByLoginAsync("Player 7/x", default);
        await client.GetCustomerByLoginAsync("player 7/X", default);

        handler.Paths.Should().Equal("/api/directory/customers/by-login/Player%207%2Fx");
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("")]
    public async Task GetCustomerByLogin_DotSegmentOrEmptyLogin_IsNotFound_WithoutARequest(string login)
    {
        var (client, handler) = Create(_ => Json(CustomerJson));

        (await client.GetCustomerByLoginAsync(login, default)).Outcome.Should().Be(DirectoryOutcome.NotFound);

        handler.Paths.Should().BeEmpty("a dot segment would resolve to another directory path");
    }

    [Fact]
    public async Task GetAgentSubtree_ReadsIds()
    {
        var (client, handler) = Create(_ => Json("""{"agentId":3,"agentIds":[3,4,9]}"""));

        var lookup = await client.GetAgentSubtreeAsync(3, default);

        lookup.Value!.AgentIds.Should().Equal(3, 4, 9);
        handler.Paths.Should().Equal("/api/directory/agents/3/subtree");
    }

    [Fact]
    public async Task GetAgentAncestry_ReadsIdsNearestFirst_AndIsCached()
    {
        var (client, handler) = Create(_ => Json("""{"agentId":3,"agentIds":[3,2,1]}"""));

        (await client.GetAgentAncestryAsync(3, default)).Value!.AgentIds.Should().Equal(3, 2, 1);
        (await client.GetAgentAncestryAsync(3, default)).Outcome.Should().Be(DirectoryOutcome.Found);

        handler.Paths.Should().Equal("/api/directory/agents/3/ancestry");
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (client, _) = Create(_ => throw new TaskCanceledException());

        var act = () => client.GetCustomerAsync(7, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>404</html>")]
    [InlineData("""{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","status":404}""")]
    public async Task NotFound_NotFromTheDirectory_IsUnavailable(string body)
    {
        // A wrong base URL or a proxy also answers 404; that must fail closed (503), not "no such customer".
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(body) });

        (await client.GetCustomerAsync(9, default)).Outcome.Should().Be(DirectoryOutcome.Unavailable);
    }

    [Fact]
    public async Task Customer_without_limits_has_null_limits()
    {
        var (client, _) = Create(_ => Json("""{"id":7,"loginName":"p7","agentId":3,"status":"Active","canWager":true,"wagerLimits":null}"""));

        (await client.GetCustomerAsync(7, default)).Value!.WagerLimits.Should().BeNull();
    }

    [Fact]
    public async Task Concurrent_misses_for_one_key_make_one_request()
    {
        var gate = new GateHandler(CustomerJson);
        var (client, _) = Create(_ => throw new InvalidOperationException(), handlerOverride: gate);

        var lookups = Enumerable.Range(0, 10).Select(_ => client.GetCustomerAsync(7, default)).ToList();
        gate.Release.SetResult();
        var results = await Task.WhenAll(lookups);

        results.Should().OnlyContain(r => r.Outcome == DirectoryOutcome.Found);
        gate.Calls.Should().Be(1);
    }

    [Fact]
    public async Task One_caller_cancelling_does_not_fail_the_others()
    {
        var gate = new GateHandler(CustomerJson);
        var (client, _) = Create(_ => throw new InvalidOperationException(), handlerOverride: gate);
        using var cts = new CancellationTokenSource();

        var cancelled = client.GetCustomerAsync(7, cts.Token);
        var patient = client.GetCustomerAsync(7, default);
        cts.Cancel();
        gate.Release.SetResult();

        await FluentActions.Awaiting(() => cancelled).Should().ThrowAsync<OperationCanceledException>();
        (await patient).Outcome.Should().Be(DirectoryOutcome.Found);
    }

    [Fact]
    public async Task Outage_logs_one_error_then_debug_until_the_interval_passes()
    {
        var clock = new ManualClock();
        var logger = new ListLogger();
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            runtime: new AccountsDirectoryRuntime(clock), logger: logger);

        await client.GetCustomerAsync(1, default);
        await client.GetCustomerAsync(2, default);
        clock.Advance(AccountsDirectoryRuntime.ErrorLogInterval);
        await client.GetCustomerAsync(3, default);

        logger.Levels.Should().Equal(LogLevel.Error, LogLevel.Debug, LogLevel.Error);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
