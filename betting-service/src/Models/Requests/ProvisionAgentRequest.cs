using Cog.Domain.Entities;

namespace BettingService.Models.Requests;

public class ProvisionAgentRequest
{
    public string   LoginName     { get; set; } = string.Empty;
    public string?  Name          { get; set; }
    /// <summary>The parent's login name. Ids differ between accounts- and betting-service.</summary>
    public string?  ParentLoginName { get; set; }
    public AgentType AgentType    { get; set; } = AgentType.Agent;
}
