using System.ComponentModel.DataAnnotations;
using AlertsService.Models;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;

namespace AlertsService.Tests.Unit;

public class EmailBodyTests
{
    private static AlertTicketDto Ticket(string login = "jsmith", string description = "Big parlay") =>
        new(1, 77, 10, login, "INET-77", "Parlay", 1234.5m, description, true, false, false, DateTime.UtcNow,
            [new AttributeDto("Line", "-110")],
            [new AlertDetailDto("Lakers -3", "NBAGAMEGAME", [new AttributeDto("Odds", "<b>+150</b>")])]);

    [Fact]
    public void HtmlBody_EncodesEveryValue_SoWagerDataCannotInjectMarkup()
    {
        var html = EmailService.BuildHtmlBody(Ticket(
            login: "<script>x</script>", description: "<a href=\"https://evil.test\">claim</a>"));

        html.Should().NotContain("<script>").And.NotContain("<a href").And.NotContain("<b>+150</b>");
        html.Should().Contain("&lt;script&gt;x&lt;/script&gt;")
            .And.Contain("&lt;a href=&quot;https://evil.test&quot;&gt;claim&lt;/a&gt;")
            .And.Contain("&lt;b&gt;+150&lt;/b&gt;");
    }

    [Fact]
    public void HtmlBody_ListsAttributesAndLegs()
    {
        var html = EmailService.BuildHtmlBody(Ticket());

        html.Should().Contain("<b>Line:</b></td><td>-110</td>")
            .And.Contain("Lakers -3")
            .And.Contain("Details:");
    }

    [Fact]
    public void HtmlBody_WithoutLegs_HasNoDetailsSection()
    {
        var ticket = Ticket() with { Details = [] };

        EmailService.BuildHtmlBody(ticket).Should().NotContain("Details:");
    }

    [Theory]
    [InlineData(1234.5, "1,234.50")]
    [InlineData(0, "0.00")]
    [InlineData(-12.345, "-12.35")]
    public void Amounts_AreFormattedTheSameOnEveryServer(decimal amount, string expected)
    {
        EmailService.FormatAmount(amount).Should().Be(expected);
        EmailService.BuildHtmlBody(Ticket() with { Amount = amount }).Should().Contain($"<td>{expected}</td>");
        EmailService.BuildTextBody(Ticket() with { Amount = amount }).Should().Contain($"Amount: {expected}");
    }

    [Fact]
    public void TextBody_IncludesTheLegs()
    {
        var text = EmailService.BuildTextBody(Ticket());

        text.Should().Contain("Customer: jsmith")
            .And.Contain("Line: -110")
            .And.Contain("- Lakers -3")
            .And.Contain("Odds: <b>+150</b>");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("70000")]
    public async Task ABadPortSetting_IsLoggedNotThrown(string port)
    {
        var logger = new Mock<ILogger<EmailService>>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Port"] = port,
        }).Build();

        await new EmailService(config, logger.Object).SendVipAlertEmailAsync("desk@example.com", "s", Ticket());

        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("d***@example.com")),
            It.Is<Exception>(e => e is InvalidOperationException && e.Message.Contains(port)),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}

public class LogRedactionTests
{
    [Theory]
    [InlineData("jsmith@example.com", "j***@example.com")]
    [InlineData("a@b", "a***@b")]
    [InlineData("@example.com", "***")]
    [InlineData("jsmith@", "***")]
    [InlineData("no-at-sign", "***")]
    [InlineData("", "(none)")]
    [InlineData("  ", "(none)")]
    [InlineData(null, "(none)")]
    public void MaskEmail_KeepsTheFirstLetterAndDomainOnly(string? email, string expected) =>
        LogRedaction.MaskEmail(email).Should().Be(expected);
}

public class RequestValidationTests
{
    private static IEnumerable<ValidationResult> Validate(IValidatableObject request) =>
        request.Validate(new ValidationContext(request));

    private static CreateAlertRequest Create(DateTime expiresAt) =>
        new(1, 1, 1, "c", "I-1", 1, 1, 10m, "d", expiresAt);

    [Fact]
    public void CreateAlert_ExpiringInTheFuture_IsValid() =>
        Validate(Create(DateTime.UtcNow.AddMinutes(5))).Should().BeEmpty();

    [Fact]
    public void CreateAlert_AlreadyExpired_IsRefused() =>
        Validate(Create(DateTime.UtcNow.AddSeconds(-1))).Single().MemberNames.Should().Equal("ExpiresAt");

    [Fact]
    public void CreateAlert_WithoutAnOffset_IsTakenAsUtc()
    {
        var request = Create(DateTime.SpecifyKind(DateTime.UtcNow.AddMinutes(-1), DateTimeKind.Unspecified));

        request.ExpiresAtUtc().Kind.Should().Be(DateTimeKind.Utc);
        Validate(request).Should().ContainSingle();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("desk@example.com")]
    [InlineData(" desk@example.com ")]
    public void VipEmail_BlankOrAPlainAddress_IsValid(string? email) =>
        Validate(new UpdateVipRequest(1, [], email)).Should().BeEmpty();

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("Desk <desk@example.com>")]
    [InlineData("desk@example.com, other@example.com")]
    [InlineData("desk@example.com\r\nBcc: other@example.com")]
    public void VipEmail_AnythingButOnePlainAddress_IsRefused(string email) =>
        Validate(new UpdateVipRequest(1, [], email)).Single().MemberNames.Should().Equal("Email");
}
