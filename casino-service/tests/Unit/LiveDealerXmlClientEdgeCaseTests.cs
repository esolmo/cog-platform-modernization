using System.Globalization;
using System.Net;
using System.Text;
using System.Web;
using CasinoService.Configuration;
using CasinoService.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CasinoService.Tests.Unit;

/// <summary>What the client sends, how it reads odd answers, and what it does when no answer comes.</summary>
public class LiveDealerXmlClientEdgeCaseTests
{
    private const string ApiBaseUrl = "https://fake-dealer.test/api/connect.php";

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> RequestXml { get; } = [];
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            RequestXml.Add(HttpUtility.ParseQueryString(request.RequestUri!.Query)["xmlStr"] ?? string.Empty);
            return Task.FromResult(respond(request, ct));
        }
    }

    /// <summary>Records every message at every level, so a test can prove what never reaches the log.</summary>
    private sealed class RecordingLogger : ILogger<LiveDealerXmlClient>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private static HttpResponseMessage Xml(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };

    private static string Response(string inner) =>
        $"""<?xml version="1.0" encoding="UTF-8" ?><ch><response>{inner}</response></ch>""";

    private static (LiveDealerXmlClient Client, Handler Handler, RecordingLogger Logger) Create(
        Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond)
    {
        var handler = new Handler(respond);
        var logger = new RecordingLogger();
        var client = new LiveDealerXmlClient(new HttpClient(handler),
            Options.Create(new CasinoOptions { ApiBaseUrl = ApiBaseUrl }), logger);
        return (client, handler, logger);
    }

    private static (LiveDealerXmlClient Client, Handler Handler, RecordingLogger Logger) Answering(string inner) =>
        Create((_, _) => Xml(Response(inner)));

    private const string Failure = """
        <playerFailure><playerFailureCode>404</playerFailureCode><playerFailureReason>No such player</playerFailureReason></playerFailure>
        """;

    // ─── Requests ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Requests_GoToTheConfiguredUrl_InTheChEnvelope_WithEveryValueEscaped()
    {
        var (client, handler, _) = Answering("<custId>1</custId>");

        await client.AddPlayerAsync("1001", "<b>Tom & \"Jerry\"</b>", "US", "10.0.0.1", "itds");

        handler.LastUri!.GetLeftPart(UriPartial.Path).Should().Be(ApiBaseUrl);
        handler.RequestXml.Single()
            .Should().StartWith("""<?xml version="1.0" encoding="UTF-8" ?><ch version="1.0"><request>""")
            .And.EndWith("</request></ch>")
            .And.Contain("<reqPlayerAdd>")
            .And.Contain("<dispName>&lt;b&gt;Tom &amp; &quot;Jerry&quot;&lt;/b&gt;</dispName>")
            .And.Contain("<countryCode>US</countryCode>")
            .And.Contain("<playerIPAddress>10.0.0.1</playerIPAddress>")
            .And.Contain("<custsource>itds</custsource>")
            .And.NotContain("<b>Tom");
    }

    [Fact]
    public async Task Amounts_AreSentAndRead_InTheInvariantCulture_WhateverTheServerCulture()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var (client, handler, _) = Answering("<transferReference>t</transferReference><remoteReference>r</remoteReference>");
            await client.InitTransferAsync("1001", 1234.5m, "BUY", 77, "chip buy");
            handler.RequestXml.Single().Should().Contain("<amount>1234.50</amount>")
                .And.Contain("<transferReference>77</transferReference>")
                .And.Contain("<transferAction>BUY</transferAction>");

            var (balanceClient, _, _) = Answering("<balance>1234.50</balance><bonusbalance>0.75</bonusbalance>");
            var balance = await balanceClient.GetBalanceAsync("1001", "nick");
            balance.Balance.Should().Be(1234.50m);
            balance.BonusBalance.Should().Be(0.75m);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public async Task Confirm_AsksTheConfirmationQuestion_OnlyWhenTold()
    {
        var (client, handler, _) = Answering("");

        await client.ConfirmTransferAsync("1001", "BUY", "t&1", "r1", includeConfirmation: true);
        await client.ConfirmTransferAsync("1001", "SALE", "t2", "r2");

        handler.RequestXml[0].Should().Contain("<confirmation><confQuestionResponse>N</confQuestionResponse></confirmation>")
            .And.Contain("<transferReference>t&amp;1</transferReference>");
        handler.RequestXml[1].Should().NotContain("<confirmation>").And.Contain("<remoteReference>r2</remoteReference>");
    }

    // ─── Answers ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task AFailureWithoutDetails_IsReportedAsUnknown()
    {
        var (client, _, _) = Answering("<playerFailure/>");

        var result = await client.LoginAsync("1001", "nick", "10.0.0.1");

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be("UNKNOWN");
        result.ErrorDescription.Should().Be("Unknown error");
    }

    [Fact]
    public async Task Login_WithoutADisplayName_KeepsTheOneItSent_AndUnreadableNumbersAreZero()
    {
        var (client, _, _) = Answering("<ticket>tk</ticket><balance>lots</balance>");

        var result = await client.LoginAsync("1001", "nick", "10.0.0.1");

        result.Success.Should().BeTrue();
        result.CustId.Should().Be("1001");
        result.Nickname.Should().Be("nick");
        result.Balance.Should().Be(0m);
        result.BonusBalance.Should().Be(0m);
        result.Playthrough.Should().Be(0m);
    }

    [Fact]
    public async Task Login_ReadsBonusAndPlaythrough()
    {
        var (client, _, _) = Answering("<dispName>Vendor</dispName><ticket>tk</ticket><balance>10</balance><bonusbalance>2.5</bonusbalance><playthrough>30</playthrough>");

        var result = await client.LoginAsync("1001", "nick", "10.0.0.1");

        result.Nickname.Should().Be("Vendor");
        result.BonusBalance.Should().Be(2.5m);
        result.Playthrough.Should().Be(30m);
    }

    [Fact]
    public async Task Failures_AreReported_ForEveryRequest()
    {
        var (client, _, _) = Answering(Failure);

        (await client.LoginAsync("1", "n", "ip")).ErrorCode.Should().Be("404");
        var balance = await client.GetBalanceAsync("1", "n");
        balance.Success.Should().BeFalse();
        balance.ErrorDescription.Should().Be("No such player");
        var init = await client.InitTransferAsync("1", 5m, "BUY", 1, "d");
        init.Success.Should().BeFalse();
        init.ErrorCode.Should().Be("404");
        var confirm = await client.ConfirmTransferAsync("1", "BUY", "t", "r");
        confirm.Success.Should().BeFalse();
        confirm.TransferReference.Should().BeNull();
    }

    [Fact]
    public async Task Confirm_ProcessedEarlier_IsASuccessWithTheReferencesItSent()
    {
        var (client, _, _) = Answering("<transferProcessedEarlier>Y</transferProcessedEarlier><transferReference>other</transferReference>");

        var result = await client.ConfirmTransferAsync("1001", "BUY", "t1", "r1");

        result.Success.Should().BeTrue();
        result.TransferReference.Should().Be("t1");
        result.RemoteReference.Should().Be("r1");
    }

    [Fact]
    public async Task Confirm_PrefersTheVendorsReferences_AndFallsBackToItsOwn()
    {
        var (vendorRefs, _, _) = Answering("<transferReference>vt</transferReference><remoteReference>vr</remoteReference>");
        var (noRefs, _, _) = Answering("");

        var withRefs = await vendorRefs.ConfirmTransferAsync("1001", "BUY", "t1", "r1");
        var without = await noRefs.ConfirmTransferAsync("1001", "BUY", "t1", "r1");

        (withRefs.TransferReference, withRefs.RemoteReference).Should().Be(("vt", "vr"));
        (without.TransferReference, without.RemoteReference).Should().Be(("t1", "r1"));
    }

    [Fact]
    public async Task Init_ReturnsTheVendorsReferences()
    {
        var (client, _, _) = Answering("<transferReference>vt</transferReference><remoteReference>vr</remoteReference>");

        var result = await client.InitTransferAsync("1001", 5m, "SALE", 3, "chip sale");

        result.Should().Be(new LiveDealerTransferResult(true, "vt", "vr", null, null));
    }

    [Fact]
    public async Task AnAnswerMissingItsElements_ReadsAsEmptyValuesAndZero()
    {
        var (client, _, _) = Answering("");

        var added = await client.AddPlayerAsync("1001", "nick", "US", "ip", "s");
        var login = await client.LoginAsync("1001", "nick", "ip");
        var balance = await client.GetBalanceAsync("1001", "nick");
        var init = await client.InitTransferAsync("1001", 5m, "BUY", 1, "d");
        var earlier = await Answering("<transferProcessedEarlier>Y</transferProcessedEarlier>").Client
            .InitTransferAsync("1001", 5m, "BUY", 1, "d");

        added.Should().Be(new LiveDealerPlayerResult(true, null, null, null, null, 0, 0, 0, null, null));
        (login.Ticket, login.ExternalPlayerId).Should().Be((null, null));
        balance.Should().Be(new LiveDealerBalanceResult(true, 0, 0, null, null));
        init.Should().Be(new LiveDealerTransferResult(true, null, null, null, null));
        earlier.Should().Be(new LiveDealerTransferResult(true, null, null, null, null));
    }

    // ─── No answer ───────────────────────────────────────────────────────────

    public static TheoryData<string> NoAnswers => new() { "network", "http500", "malformed", "dtd", "timeout" };

    private static Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> NoAnswer(string kind) => kind switch
    {
        "network"   => (_, _) => throw new HttpRequestException("connection refused"),
        "http500"   => (_, _) => Xml(Response("<balance>1</balance>"), HttpStatusCode.InternalServerError),
        "malformed" => (_, _) => Xml("<ch><response>"),
        "dtd"       => (_, _) => Xml("""<?xml version="1.0"?><!DOCTYPE ch [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;">]><ch><response><balance>&b;</balance></response></ch>"""),
        _           => (_, _) => throw new TaskCanceledException("HttpClient.Timeout elapsed"),
    };

    [Theory]
    [MemberData(nameof(NoAnswers))]
    public async Task NoUsableAnswer_IsNoResponse_ForEveryRequest(string kind)
    {
        var (client, _, logger) = Create(NoAnswer(kind));

        var add     = await client.AddPlayerAsync("1", "n", "US", "ip", "s");
        var login   = await client.LoginAsync("1", "n", "ip");
        var balance = await client.GetBalanceAsync("1", "n");
        var init    = await client.InitTransferAsync("1", 5m, "BUY", 1, "d");
        var confirm = await client.ConfirmTransferAsync("1", "BUY", "t", "r");
        var results = new[]
        {
            (add.Success, add.ErrorCode), (login.Success, login.ErrorCode), (balance.Success, balance.ErrorCode),
            (init.Success, init.ErrorCode), (confirm.Success, confirm.ErrorCode),
        };

        results.Should().AllBeEquivalentTo((false, LiveDealerErrorCodes.NoResponse));
        logger.Messages.Should().Contain("[LiveDealer] Request failed");
    }

    [Fact]
    public async Task ACallerThatGivesUp_GetsACancellation_NotAVendorError()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var (client, _, _) = Create((_, ct) => { ct.ThrowIfCancellationRequested(); return Xml(Response("")); });

        var act = () => client.GetBalanceAsync("1", "n", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TheSessionTicket_NeverReachesTheLog()
    {
        var (client, _, logger) = Answering("<ticket>secret-session-ticket</ticket><balance>5</balance>");

        (await client.LoginAsync("1001", "nick", "10.0.0.1")).Ticket.Should().Be("secret-session-ticket");

        logger.Messages.Should().NotBeEmpty()
            .And.NotContain(m => m.Contains("secret-session-ticket"))
            .And.Contain(m => m.Contains("← ch ("));
    }
}
