using System.Net;
using System.Net.Sockets;
using System.Text;
using AlertsService.Models;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;

namespace AlertsService.Tests.Unit;

/// <summary>
/// A minimal SMTP server on a loopback port: enough of RFC 5321 for MailKit to send one message,
/// recording the commands and the message data.
/// </summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task _serving;

    public FakeSmtpServer(bool advertiseAuth)
    {
        _listener.Start();
        _serving = ServeOneAsync(advertiseAuth);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public List<string> Commands { get; } = [];
    public string Data { get; private set; } = string.Empty;

    private async Task ServeOneAsync(bool advertiseAuth)
    {
        using var client = await _listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

        await writer.WriteLineAsync("220 fake.smtp ready");
        while (await reader.ReadLineAsync() is { } line)
        {
            Commands.Add(line);
            var verb = line.Split(' ')[0].ToUpperInvariant();
            switch (verb)
            {
                case "EHLO":
                    await writer.WriteLineAsync(advertiseAuth ? "250-fake.smtp\r\n250 AUTH PLAIN LOGIN" : "250 fake.smtp");
                    break;
                case "AUTH":
                    await writer.WriteLineAsync("235 2.7.0 Authenticated");
                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                        data.AppendLine(dataLine);
                    Data = data.ToString();
                    await writer.WriteLineAsync("250 2.0.0 Queued");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 Bye");
                    return;
                default:
                    await writer.WriteLineAsync("250 OK");
                    break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        try { await _serving.WaitAsync(TimeSpan.FromSeconds(5)); } catch { /* a test that failed early left it waiting */ }
    }
}

public class EmailDeliveryTests
{
    private static readonly AlertTicketDto Ticket =
        new(1, 77, 10, "<b>jsmith</b>", "INET-77", "Parlay", 50m, "Big parlay", true, false, false, DateTime.UtcNow, [], []);

    private static EmailService Service(int port, ILogger<EmailService> logger, string? user = null, string? password = null) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:From"]     = "alerts@cog.test",
            ["Email:Host"]     = "127.0.0.1",
            ["Email:Port"]     = port.ToString(),
            ["Email:Username"] = user,
            ["Email:Password"] = password,
        }).Build(), logger);

    [Fact]
    public async Task SendsTheMessage_WithoutLoggingIn_WhenNoCredentialsAreConfigured()
    {
        await using var smtp = new FakeSmtpServer(advertiseAuth: true);
        var logger = new Mock<ILogger<EmailService>>();

        await Service(smtp.Port, logger.Object).SendVipAlertEmailAsync("desk@example.com", "VIP — jsmith", Ticket);
        await smtp.DisposeAsync();

        smtp.Commands.Should().Contain(c => c.StartsWith("MAIL FROM:<alerts@cog.test>"))
            .And.Contain(c => c.StartsWith("RCPT TO:<desk@example.com>"))
            .And.NotContain(c => c.StartsWith("AUTH"));
        smtp.Data.Should().Contain("To: desk@example.com").And.Contain("<td>&lt;b&gt;jsmith&lt;/b&gt;</td>").And.NotContain("<td><b>jsmith</b></td>");
        logger.Verify(l => l.Log(LogLevel.Information, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((s, _) => s.ToString()!.Contains("d***@example.com") && !s.ToString()!.Contains("desk@")),
            null, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task LogsIn_WhenCredentialsAreConfigured()
    {
        await using var smtp = new FakeSmtpServer(advertiseAuth: true);

        await Service(smtp.Port, Mock.Of<ILogger<EmailService>>(), "relay", "secret")
            .SendVipAlertEmailAsync("desk@example.com", "VIP", Ticket);
        await smtp.DisposeAsync();

        smtp.Commands.Should().Contain(c => c.StartsWith("AUTH"));
        smtp.Data.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("relay", null)]
    [InlineData(null, "secret")]
    public async Task OnlyHalfTheCredentials_SendsWithoutLoggingIn(string? user, string? password)
    {
        await using var smtp = new FakeSmtpServer(advertiseAuth: true);

        await Service(smtp.Port, Mock.Of<ILogger<EmailService>>(), user, password)
            .SendVipAlertEmailAsync("desk@example.com", "VIP", Ticket);
        await smtp.DisposeAsync();

        smtp.Commands.Should().NotContain(c => c.StartsWith("AUTH"));
        smtp.Data.Should().NotBeEmpty();
    }

    [Fact]
    public async Task WithNoPortConfigured_Uses587()
    {
        var logger = new Mock<ILogger<EmailService>>();
        var service = new EmailService(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Host"] = "127.0.0.1",
        }).Build(), logger.Object);

        await service.SendVipAlertEmailAsync("desk@example.com", "VIP", Ticket);

        // Nothing listens on 587 here: the failure is a connection error, not a bad setting.
        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.Is<Exception>(e => !(e is InvalidOperationException)), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
