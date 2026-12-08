using AlertsService.Models;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using static System.Net.WebUtility;

namespace AlertsService.Services;

/// <summary>
/// Sends VIP alert notification emails via SMTP using MailKit.
/// Replaces nodemailer SMTP transport from InstantAction/ac/app.js.
/// Failures are logged, never thrown: a lost notification must not fail the alerts request.
/// Every value in the HTML body is encoded: login names, descriptions and attributes come
/// from wager data, and must not inject markup or links into the agent's mail.
/// </summary>
public class EmailService(IConfiguration config, ILogger<EmailService> logger) : IEmailService
{
    public async Task SendVipAlertEmailAsync(
        string toAddress,
        string subject,
        AlertTicketDto ticket,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toAddress))
        {
            logger.LogDebug("No email address configured; skipping VIP alert email for wager {WagerNumber}", ticket.WagerNumber);
            return;
        }

        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(config["Email:From"] ?? "alerts@cog.local"));
            message.To.Add(MailboxAddress.Parse(toAddress));
            message.Subject = subject;

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = BuildHtmlBody(ticket),
                TextBody = BuildTextBody(ticket)
            };
            message.Body = bodyBuilder.ToMessageBody();

            using var smtp = new SmtpClient();
            await smtp.ConnectAsync(
                config["Email:Host"] ?? "localhost",
                SmtpPort(),
                SecureSocketOptions.StartTlsWhenAvailable,
                ct);

            var user = config["Email:Username"];
            var pass = config["Email:Password"];
            if (!string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pass))
                await smtp.AuthenticateAsync(user, pass, ct);

            await smtp.SendAsync(message, ct);
            await smtp.DisconnectAsync(true, ct);

            logger.LogInformation("Sent VIP alert email to {Email} for wager {WagerNumber}", LogRedaction.MaskEmail(toAddress), ticket.WagerNumber);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send VIP alert email to {Email} for wager {WagerNumber}", LogRedaction.MaskEmail(toAddress), ticket.WagerNumber);
        }
    }

    private int SmtpPort()
    {
        var configured = config["Email:Port"];
        if (string.IsNullOrWhiteSpace(configured)) return 587;
        if (int.TryParse(configured, out var port) && port is > 0 and <= 65535) return port;
        throw new InvalidOperationException($"Email:Port '{configured}' is not a TCP port.");
    }

    internal static string BuildHtmlBody(AlertTicketDto ticket)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<table cellpadding='4' cellspacing='0' style='font-family:sans-serif;font-size:13px;'>");
        sb.Append($"<tr><td><b>Customer:</b></td><td>{HtmlEncode(ticket.CustomerLoginName)}</td></tr>");
        sb.Append($"<tr><td><b>Wager #:</b></td><td>{HtmlEncode(ticket.InetWagerNumber)}</td></tr>");
        sb.Append($"<tr><td><b>Amount:</b></td><td>{FormatAmount(ticket.Amount)}</td></tr>");

        foreach (var attr in ticket.Attributes)
            sb.Append($"<tr><td><b>{HtmlEncode(attr.Name)}:</b></td><td>{HtmlEncode(attr.Value)}</td></tr>");

        sb.Append($"<tr><td><b>Description:</b></td><td>{HtmlEncode(ticket.Description)}</td></tr>");

        if (ticket.Details.Count > 0)
        {
            sb.Append("<tr><td colspan='2'><b>Details:</b><br/><table cellpadding='2'>");
            foreach (var detail in ticket.Details)
            {
                sb.Append($"<tr><td colspan='2'>{HtmlEncode(detail.Description)}</td></tr>");
                foreach (var a in detail.Attributes)
                    sb.Append($"<tr><td>{HtmlEncode(a.Name)}:</td><td>{HtmlEncode(a.Value)}</td></tr>");
            }
            sb.Append("</table></td></tr>");
        }

        sb.Append("</table>");
        return sb.ToString();
    }

    /// <summary>"1,234.50": the same on every server, whatever its culture (a container's invariant culture printed "¤").</summary>
    internal static string FormatAmount(decimal amount) => amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

    internal static string BuildTextBody(AlertTicketDto ticket)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Customer: {ticket.CustomerLoginName}");
        sb.AppendLine($"Wager #: {ticket.InetWagerNumber}");
        sb.AppendLine($"Amount: {FormatAmount(ticket.Amount)}");
        foreach (var attr in ticket.Attributes)
            sb.AppendLine($"{attr.Name}: {attr.Value}");
        sb.AppendLine($"Description: {ticket.Description}");
        foreach (var detail in ticket.Details)
        {
            sb.AppendLine($"- {detail.Description}");
            foreach (var a in detail.Attributes)
                sb.AppendLine($"    {a.Name}: {a.Value}");
        }
        return sb.ToString();
    }
}
