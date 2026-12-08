using AlertsService.Data;
using AlertsService.Entities;
using AlertsService.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AlertsService.Services;

/// <summary>
/// Retrieves action alert data from the database.
/// Replaces the GetActionAlertTicket WCF operation from COGLib/ActionAlert/ActionAlert.cs.
/// </summary>
public class AlertDataService(AlertsDbContext db, ILogger<AlertDataService> logger) : IAlertDataService
{
    public async Task<IReadOnlyList<AlertTicketDto>> GetActionAlertsAsync(
        AlertFilterRequest filter,
        CancellationToken ct = default)
    {
        logger.LogDebug("Fetching action alerts for agent {AgentId}, filter amount {Amount}",
            filter.AgentId, filter.FilterAmount);

        var allowedTypes   = AlertFilterParser.ParseTypes(filter.TypesFilter);
        var excludedSports = AlertFilterParser.ParseExcludedSports(filter.SportsFilter);

        var query = db.AlertTickets
            .Include(t => t.Attributes)
            .Include(t => t.Details).ThenInclude(d => d.Attributes)
            .Where(t => t.AgentId == filter.AgentId)
            .Where(t => t.ExpiresAt > DateTime.UtcNow)
            .Where(t => t.WagerNumber > filter.LastWagerNumber)
            .Where(t => t.Amount >= (decimal)filter.FilterAmount);

        if (allowedTypes.Count > 0)
            query = query.Where(t => allowedTypes.Contains((int)t.AlertType));

        // Legacy hid a ticket when any of its legs is in an excluded sport.
        if (excludedSports.Count > 0)
            query = query.Where(t => !t.Details.Any(d => excludedSports.Contains(d.SportKey.ToUpper())));

        if (!filter.ShowSharp)
            query = query.Where(t => !t.IsSharpAction);

        if (!filter.ShowSquare)
            query = query.Where(t => !t.IsSquareAction);

        var tickets = await query
            .OrderByDescending(t => t.InsertedAt)
            .Take(200)
            .ToListAsync(ct);

        return tickets.Select(MapToDto).ToList().AsReadOnly();
    }

    public async Task<IReadOnlyList<CustomerRefDto>> GetCustomersAsync(int agentId, CancellationToken ct = default)
    {
        // Returns VIP customers currently tracked for this agent.
        // Full customer lists are owned by accounts-service; the alerts service
        // maintains only the subset an agent has opted to monitor.
        var settings = await db.AgentVipSettings
            .Include(v => v.VipCustomers)
            .FirstOrDefaultAsync(v => v.AgentId == agentId, ct);

        if (settings is null)
            return [];

        return settings.VipCustomers
            .Select(c => new CustomerRefDto(c.CustomerId, c.CustomerLoginName))
            .OrderBy(c => c.LoginName)
            .ToList()
            .AsReadOnly();
    }

    public async Task<VipSettingsDto> GetVipSettingsAsync(int agentId, CancellationToken ct = default)
    {
        var settings = await db.AgentVipSettings
            .Include(v => v.VipCustomers)
            .FirstOrDefaultAsync(v => v.AgentId == agentId, ct);

        if (settings is null)
            return new VipSettingsDto([], string.Empty);

        var customers = settings.VipCustomers
            .Select(c => new CustomerRefDto(c.CustomerId, c.CustomerLoginName))
            .OrderBy(c => c.LoginName)
            .ToList()
            .AsReadOnly();

        return new VipSettingsDto(customers, settings.NotificationEmail);
    }

    public async Task UpdateVipSettingsAsync(UpdateVipRequest request, CancellationToken ct = default)
    {
        try
        {
            await ApplyVipSettingsAsync(request, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Another request created this agent's settings first (unique AgentId): apply on top of them.
            logger.LogInformation("VIP settings for agent {AgentId} were created concurrently; applying again", request.AgentId);
            db.ChangeTracker.Clear();
            await ApplyVipSettingsAsync(request, ct);
        }

        logger.LogInformation("Updated VIP settings for agent {AgentId}: {Count} VIPs, email {Email}",
            request.AgentId, request.Customers.Count, LogRedaction.MaskEmail(request.Email));
    }

    private async Task ApplyVipSettingsAsync(UpdateVipRequest request, CancellationToken ct)
    {
        var settings = await db.AgentVipSettings
            .Include(v => v.VipCustomers)
            .FirstOrDefaultAsync(v => v.AgentId == request.AgentId, ct);

        if (settings is null)
        {
            settings = new AgentVipSettings { AgentId = request.AgentId };
            db.AgentVipSettings.Add(settings);
        }

        settings.NotificationEmail = request.Email?.Trim() ?? string.Empty;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.VipCustomers.Clear();

        foreach (var customer in request.Customers.DistinctBy(c => c.Id))
        {
            settings.VipCustomers.Add(new AgentVipCustomer
            {
                CustomerId = customer.Id,
                CustomerLoginName = customer.LoginName
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    public async Task<string> GetAgentEmailAsync(int agentId, CancellationToken ct = default)
    {
        var settings = await db.AgentVipSettings
            .Where(v => v.AgentId == agentId)
            .Select(v => v.NotificationEmail)
            .FirstOrDefaultAsync(ct);

        return settings ?? string.Empty;
    }

    public async Task<AlertTicketDto> CreateAlertAsync(CreateAlertRequest request, CancellationToken ct = default)
    {
        // Legacy flagged a wager VIP when its customer is on the agent's VIP list.
        var isVip = await db.AgentVipCustomers.AnyAsync(
            c => c.CustomerId == request.CustomerId && c.AgentVipSettings.AgentId == request.AgentId, ct);

        var ticket = new AlertTicket
        {
            WagerNumber = request.WagerNumber,
            AgentId = request.AgentId,
            CustomerId = request.CustomerId,
            CustomerLoginName = request.CustomerLoginName,
            InetWagerNumber = request.InetWagerNumber,
            WagerType = (WagerType)request.WagerType,
            AlertType = (AlertType)request.AlertType,
            Amount = request.Amount,
            Description = request.Description,
            IsVipAlert = isVip,
            VipAgentId = isVip ? request.AgentId : 0,
            InsertedAt = DateTime.UtcNow,
            ExpiresAt = request.ExpiresAtUtc()
        };

        db.AlertTickets.Add(ticket);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Created alert {Id} for agent {AgentId}, wager {WagerNumber}",
            ticket.Id, ticket.AgentId, ticket.WagerNumber);

        return MapToDto(ticket);
    }

    public async Task<bool> DismissAlertAsync(int id, CancellationToken ct = default)
    {
        var ticket = await db.AlertTickets.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (ticket is null)
            return false;

        db.AlertTickets.Remove(ticket);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> TryClaimVipEmailAsync(int id, CancellationToken ct = default)
    {
        // One atomic UPDATE: of two concurrent polls, only one sees a row changed and sends.
        var claimed = await db.AlertTickets
            .Where(t => t.Id == id && t.IsVipAlert && t.VipEmailSentAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.VipEmailSentAt, DateTime.UtcNow), ct);
        return claimed == 1;
    }

    public Task<int?> GetAlertAgentIdAsync(int id, CancellationToken ct = default) =>
        db.AlertTickets.Where(t => t.Id == id).Select(t => (int?)t.AgentId).FirstOrDefaultAsync(ct);

    private static AlertTicketDto MapToDto(AlertTicket ticket) =>
        new(
            ticket.Id,
            ticket.WagerNumber,
            ticket.AgentId,
            ticket.CustomerLoginName,
            ticket.InetWagerNumber,
            ticket.WagerType.ToString(),
            ticket.Amount,
            ticket.Description,
            ticket.IsVipAlert,
            ticket.IsSharpAction,
            ticket.IsSquareAction,
            ticket.InsertedAt,
            ticket.Attributes
                .Select(a => new AttributeDto(a.Name, a.Value))
                .ToList()
                .AsReadOnly(),
            ticket.Details
                .Select(d => new AlertDetailDto(
                    d.Description,
                    d.SportKey,
                    d.Attributes.Select(a => new AttributeDto(a.Name, a.Value)).ToList().AsReadOnly()))
                .ToList()
                .AsReadOnly()
        );

}
