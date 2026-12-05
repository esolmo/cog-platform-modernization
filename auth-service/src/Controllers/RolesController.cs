using AuthService.Configuration;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.Controllers;

/// <summary>
/// Role and permission management. Administrators call it directly; admin-service calls it
/// with its service token and names the acting administrator in <see cref="ActingUser.HeaderName"/>.
/// </summary>
[ApiController]
[Route("api/roles")]
[Authorize(Policy = UserAdministrationPolicies.Administer)]
public class RolesController(IRoleService roleService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<RoleResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRoles(CancellationToken ct) =>
        Ok(await roleService.GetRolesAsync(ct));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(RoleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRole(int id, CancellationToken ct)
    {
        var result = await roleService.GetRoleAsync(id, ct);
        return result.IsSuccess ? Ok(result.Value) : NotFound();
    }

    [HttpPost]
    [ProducesResponseType(typeof(RoleResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        var result = await roleService.CreateRoleAsync(request, AuditName(), ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetRole), new { id = result.Value!.Id }, result.Value)
            : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>Description, active flag and the full permission list.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(RoleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateRole(int id, [FromBody] UpdateRoleRequest request, CancellationToken ct)
    {
        var result = await roleService.UpdateRoleAsync(id, request, AuditName(), ct);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteRole(int id, CancellationToken ct)
    {
        var result = await roleService.DeleteRoleAsync(id, AuditName(), ct);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
    }

    private string AuditName() =>
        ActingUser.ResolveAuditName(User.ToCogPrincipal(), Request.Headers[ActingUser.HeaderName].FirstOrDefault());

    private IActionResult Failure(string? error, string? errorCode) => errorCode switch
    {
        "NOT_FOUND"                                        => NotFound(),
        "DUPLICATE_ROLE" or "SYSTEM_ROLE" or "ROLE_IN_USE" => Conflict(new ProblemDetails { Title = error, Detail = errorCode, Status = 409 }),
        _                                                  => BadRequest(new ProblemDetails { Title = error, Detail = errorCode })
    };
}

[ApiController]
[Route("api/permissions")]
[Authorize(Policy = UserAdministrationPolicies.Administer)]
public class PermissionsController(IRoleService roleService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<PermissionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPermissions(CancellationToken ct) =>
        Ok(await roleService.GetPermissionsAsync(ct));
}
