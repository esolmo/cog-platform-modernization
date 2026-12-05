using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Cog.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AuthService.Entities;
using Cog.ServiceDefaults.Security;

namespace AuthService.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
public class UsersController(IUserService userService) : ControllerBase
{
    [HttpGet]
    [Authorize(Roles = "Admin,MasterAgent")]
    [ProducesResponseType(typeof(PagedResult<UserInfoResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var result = await userService.GetUsersAsync(page, pageSize, ct);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUser(int id, CancellationToken ct)
    {
        // Users may read their own profile; reading others requires an administrative role.
        var caller = User.ToCogPrincipal();
        if (caller.UserId != id && !caller.HasUnrestrictedAccess && !caller.IsInRole(RoleNames.MasterAgent))
            return Forbid();

        var result = await userService.GetUserByIdAsync(id, ct);
        if (!result.IsSuccess) return NotFound();
        return Ok(result.Value);
    }

    /// <summary>
    /// Admins and internal services (provisioning) may create any login. Master agents may only
    /// create Agent/SubAgent/CustomerWeb logins that are not linked to a domain entity.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "Admin,MasterAgent,Service")]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var result = await userService.CreateUserAsync(request, User.ToCogPrincipal(), ct);

        if (!result.IsSuccess)
            return result.ErrorCode == "FORBIDDEN"
                ? StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails { Title = result.Error, Status = 403 })
                : BadRequest(new ProblemDetails { Title = result.Error, Detail = result.ErrorCode });

        return CreatedAtAction(nameof(GetUser), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:int}/roles/{roleId:int}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignRole(int id, int roleId, CancellationToken ct)
    {
        var assignedBy = User.ToCogPrincipal().AuditName;
        var result     = await userService.AssignRoleAsync(id, roleId, assignedBy, ct);

        if (!result.IsSuccess)
            return result.ErrorCode == "NOT_FOUND" || result.ErrorCode == "ROLE_NOT_FOUND"
                ? NotFound()
                : BadRequest(new ProblemDetails { Title = result.Error });

        return NoContent();
    }

    [HttpDelete("{id:int}/roles/{roleId:int}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveRole(int id, int roleId, CancellationToken ct)
    {
        await userService.RemoveRoleAsync(id, roleId, ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeactivateUser(int id, CancellationToken ct)
    {
        var result = await userService.DeactivateUserAsync(id, ct);
        if (!result.IsSuccess) return NotFound();
        return NoContent();
    }

    [HttpPut("{id:int}/password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword(
        int id,
        [FromBody] ChangePasswordRequest request,
        CancellationToken ct)
    {
        // Users can only change their own password unless they are Admin
        var caller = User.ToCogPrincipal();
        if (caller.UserId is null && !caller.IsAdmin) return Unauthorized();
        if (caller.UserId != id && !caller.IsAdmin)
            return Forbid();

        var result = await userService.ChangePasswordAsync(id, request, ct);
        if (!result.IsSuccess)
            return BadRequest(new ProblemDetails { Title = result.Error, Detail = result.ErrorCode });

        return NoContent();
    }
}
