using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AlertsService.Hubs;

/// <summary>
/// SignalR hub replacing Socket.IO /al namespace from InstantAction/ac/app.js.
///
/// Client events (server → client):
///   "alert"     — new alert ticket, delivered only to the owning agent's group and to admins
///   "unAlert"   — alert dismissed (customer ID), same targeting
///   "connected" — confirms connection with the login name
///
/// Client → server events:
///   "echo"      — keepalive ping (no response required)
///
/// Groups (review finding #9): an agent login (user_type Agent) joins <c>agent:{domain_id}</c>;
/// Admin joins <see cref="AdminsGroup"/>. Other logins receive nothing.
/// </summary>
[Authorize]
public class AlertHub(ILogger<AlertHub> logger) : Hub
{
    public const string AdminsGroup = "admins";

    public override async Task OnConnectedAsync()
    {
        var caller = Context.User.ToCogPrincipal();

        if (caller.AgentId is { } agentId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, AgentGroup(agentId));
            logger.LogInformation("Agent {AgentName} (ID {AgentId}) connected via SignalR", caller.LoginName, agentId);
        }
        else if (caller.IsAdmin)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminsGroup);
            logger.LogInformation("Admin {Login} connected via SignalR", caller.LoginName);
        }
        else
        {
            logger.LogInformation("{Login} ({UserType}) connected via SignalR without alert subscriptions",
                caller.LoginName, caller.UserType);
        }

        // Confirm connection (replaces socket.emit('au', username) in legacy code)
        await Clients.Caller.SendAsync("connected", caller.LoginName);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("{Login} disconnected from SignalR", Context.User.ToCogPrincipal().LoginName);
        return base.OnDisconnectedAsync(exception);
    }

    public Task Echo() => Task.CompletedTask; // keepalive, no response needed

    public static string AgentGroup(int agentId) => $"agent:{agentId}";
}
