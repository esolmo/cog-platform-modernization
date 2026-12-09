namespace AccountsService.Models.Responses;

/// <summary>
/// The agent's IP Checker (legacy <c>AgIpReport.asp</c>): addresses its players signed in from
/// since <see cref="Since"/>, each with the players who used it. An address shared by players is
/// not proof of anything: some providers give many customers one address.
/// </summary>
public sealed record IpReportResponse(int Days, DateTimeOffset Since, IReadOnlyList<IpAddressGroup> Addresses);

/// <summary>One address and the agent's players who signed in from it.</summary>
public sealed record IpAddressGroup(string IpAddress, DateTime FirstAt, DateTime LastAt, IReadOnlyList<IpPlayer> Players);

/// <summary>A player's sign-ins from one address.</summary>
public sealed record IpPlayer(int CustomerId, string LoginName, int AgentId, string AgentLoginName, int Logins, DateTime FirstAt, DateTime LastAt);
