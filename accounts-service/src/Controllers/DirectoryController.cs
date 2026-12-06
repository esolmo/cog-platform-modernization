using AccountsService.Services;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountsService.Controllers;

/// <summary>
/// Read-only directory for other services (service tokens only): customers with status and
/// wager limits, and agent subtrees and ancestries. Other services read this instead of keeping their own
/// copies (review finding #20, phase 1). Callers use <c>IAccountsDirectoryClient</c>.
/// </summary>
[ApiController]
[Route("api/directory")]
[Authorize(Roles = CogRoles.Service)]
public class DirectoryController(IDirectoryService directory) : ControllerBase
{
    [HttpGet("customers/{customerId:int}")]
    [ProducesResponseType<DirectoryCustomer>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomer(int customerId, CancellationToken ct) =>
        await directory.GetCustomerAsync(customerId, ct) is { } customer ? Ok(customer) : DirectoryNotFound();

    [HttpGet("customers/by-login/{loginName}")]
    [ProducesResponseType<DirectoryCustomer>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomerByLogin(string loginName, CancellationToken ct) =>
        await directory.GetCustomerByLoginAsync(loginName, ct) is { } customer ? Ok(customer) : DirectoryNotFound();

    [HttpGet("agents/{agentId:int}/subtree")]
    [ProducesResponseType<DirectoryAgentSubtree>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAgentSubtree(int agentId, CancellationToken ct) =>
        await directory.GetAgentSubtreeAsync(agentId, ct) is { } subtree ? Ok(subtree) : DirectoryNotFound();

    /// <summary>The agent and the agents above it, nearest first (shade inheritance in betting-service).</summary>
    [HttpGet("agents/{agentId:int}/ancestry")]
    [ProducesResponseType<DirectoryAgentAncestry>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAgentAncestry(int agentId, CancellationToken ct) =>
        await directory.GetAgentAncestryAsync(agentId, ct) is { } ancestry ? Ok(ancestry) : DirectoryNotFound();

    /// <summary>A 404 the client can tell apart from a routing or proxy 404.</summary>
    private NotFoundObjectResult DirectoryNotFound() => NotFound(new ProblemDetails
    {
        Type   = DirectoryProblemTypes.NotFound,
        Title  = "Not found in the accounts directory",
        Status = StatusCodes.Status404NotFound
    });
}
