using System.Net;
using AccountsService.Services;
using Cog.ServiceDefaults.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Unit;

public class BettingProvisioningServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct));
            return respond(request);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<EventId> EventIds { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => EventIds.Add(eventId);
    }

    private static (BettingProvisioningService Sut, StubHandler Handler, CapturingLogger<BettingProvisioningService> Logger)
        Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(ServiceClientNames.BettingService)
            .Returns(new HttpClient(handler) { BaseAddress = new Uri("http://betting.test/") });
        var logger = new CapturingLogger<BettingProvisioningService>();
        return (new BettingProvisioningService(factory, logger), handler, logger);
    }

    [Fact]
    public async Task ProvisionAgent_SendsParentLoginName_NotAnId()
    {
        var (sut, handler, logger) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await sut.ProvisionAgentAsync("sub01", "Sub", "agent01", 3);

        handler.Bodies.Should().ContainSingle();
        handler.Bodies[0].Should().Contain("\"parentLoginName\":\"agent01\"").And.NotContain("parentAgentId");
        logger.EventIds.Should().NotContain(ProvisioningTelemetry.FailedEventId);
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ProvisionAgent_Rejected_ReportsFailure(HttpStatusCode status)
    {
        var (sut, _, logger) = Create(_ => new HttpResponseMessage(status) { Content = new StringContent("{}") });

        await sut.ProvisionAgentAsync("sub01", "Sub", "missing", 3);

        logger.EventIds.Should().Contain(ProvisioningTelemetry.FailedEventId);
    }

    [Fact]
    public async Task ProvisionCustomer_Unreachable_ReportsFailureWithoutThrowing()
    {
        var (sut, _, logger) = Create(_ => throw new HttpRequestException("connection refused"));

        var act = () => sut.ProvisionCustomerAsync("cust01", "agent01", null, null, 1, 1, 1, 1, 100);

        await act.Should().NotThrowAsync();
        logger.EventIds.Should().Contain(ProvisioningTelemetry.FailedEventId);
    }
}
