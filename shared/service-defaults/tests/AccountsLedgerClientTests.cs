using System.Net;
using System.Text;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class AccountsLedgerClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (AccountsLedgerClient Client, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://accounts.test/") };
        return (new AccountsLedgerClient(http, NullLogger<AccountsLedgerClient>.Instance), handler);
    }

    [Fact]
    public async Task HoldAsync_Success_PostsToHoldsAndReadsAvailableCredit()
    {
        var (client, handler) = Create(_ => Json(HttpStatusCode.OK, """{"availableCredit": 450.25}"""));

        var result = await client.HoldAsync("betting:wager:T1", LedgerCustomer.ByLoginName("player1"), 50m, "Straight", default);

        result.IsSuccess.Should().BeTrue();
        result.AvailableCredit.Should().Be(450.25m);
        handler.Calls.Should().ContainSingle();
        handler.Calls[0].Method.Should().Be(HttpMethod.Post);
        handler.Calls[0].Path.Should().Be("/api/ledger/holds");
        handler.Calls[0].Body.Should().Contain("\"reference\":\"betting:wager:T1\"")
            .And.Contain("\"customerLoginName\":\"player1\"")
            .And.Contain("\"amount\":50");
    }

    [Fact]
    public async Task SettleAsync_EscapesReferenceInPath()
    {
        var (client, handler) = Create(_ => Json(HttpStatusCode.OK, "{}"));

        var result = await client.SettleAsync("betting:wager:T 1/x", -50m, default);

        result.IsSuccess.Should().BeTrue();
        result.AvailableCredit.Should().BeNull();
        handler.Calls[0].Path.Should().Be("/api/ledger/holds/betting%3Awager%3AT%201%2Fx/settle");
        handler.Calls[0].Body.Should().Contain("\"netAmount\":-50");
    }

    [Fact]
    public async Task DebitAsync_SendsNumericEntryType()
    {
        var (client, handler) = Create(_ => Json(HttpStatusCode.OK, "{}"));

        await client.DebitAsync("lottery:ticket:1", LedgerCustomer.ById(1001), 10m, LedgerEntryType.CasinoAdjustment, null, default);

        handler.Calls[0].Path.Should().Be("/api/ledger/debits");
        handler.Calls[0].Body.Should().Contain("\"customerId\":1001").And.Contain("\"type\":9");
    }

    [Fact]
    public async Task Unprocessable_InsufficientCredit_MapsToInsufficientCredit()
    {
        var (client, _) = Create(_ => Json(HttpStatusCode.UnprocessableEntity,
            """{"errorCode":"INSUFFICIENT_CREDIT","error":"Not enough credit"}"""));

        var result = await client.DebitAsync("r1", LedgerCustomer.ById(1), 10m, LedgerEntryType.CasinoAdjustment, null, default);

        result.Outcome.Should().Be(LedgerOutcome.InsufficientCredit);
        result.ErrorCode.Should().Be("INSUFFICIENT_CREDIT");
        result.Error.Should().Be("Not enough credit");
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "REFERENCE_CONFLICT")]
    [InlineData(HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "CUSTOMER_INACTIVE")]
    public async Task OtherClientErrors_MapToRejected(HttpStatusCode status, string code)
    {
        var (client, _) = Create(_ => Json(status, $$"""{"errorCode":"{{code}}"}"""));

        var result = await client.ReleaseAsync("r1", default);

        result.Outcome.Should().Be(LedgerOutcome.Rejected);
        result.ErrorCode.Should().Be(code);
    }

    [Fact]
    public async Task ServerError_MapsToUnavailable()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var result = await client.CreditAsync("r1", LedgerCustomer.ById(1), 5m, LedgerEntryType.ManualCorrection, null, default);

        result.Outcome.Should().Be(LedgerOutcome.Unavailable);
    }

    [Fact]
    public async Task NetworkFailure_MapsToUnavailable()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("connection refused"));

        var result = await client.HoldAsync("r1", LedgerCustomer.ById(1), 5m, null, default);

        result.Outcome.Should().Be(LedgerOutcome.Unavailable);
        result.ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Fact]
    public async Task CallerCancellation_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (client, _) = Create(_ => throw new TaskCanceledException());

        var act = () => client.HoldAsync("r1", LedgerCustomer.ById(1), 5m, null, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GetAvailableCreditAsync_ReadsValue_OrNullOnFailure()
    {
        var (ok, okHandler) = Create(_ => Json(HttpStatusCode.OK, """{"availableCredit": 99.5}"""));
        (await ok.GetAvailableCreditAsync(7, default)).Should().Be(99.5m);
        okHandler.Calls[0].Path.Should().Be("/api/customers/7/balance");

        var (failing, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        (await failing.GetAvailableCreditAsync(7, default)).Should().BeNull("a failure must never look like a zero balance");

        var (garbled, _) = Create(_ => Json(HttpStatusCode.OK, "not json"));
        (await garbled.GetAvailableCreditAsync(7, default)).Should().BeNull();
    }
}
