using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using Cog.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AuthService.Entities;
using AuthService.Configuration;
using Cog.ServiceDefaults.Security;

namespace AuthService.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
public class UsersController(IUserService userService, UserAdministrationAccess administration) : ControllerBase
{
    /// <summary>
    /// Administrators see everyone; a master agent sees only the logins it created.
    /// <paramref name="userType"/> narrows the list (admin-ui asks for <c>Employee</c>: staff only).
    /// </summary>
    [HttpGet]
    [Authorize(Policy = UserAdministrationPolicies.CreateOrList)]
    [ProducesResponseType(typeof(PagedResult<UserInfoResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] UserType? userType = null,
        CancellationToken ct = default)
    {
        var caller = User.ToCogPrincipal();
        var createdBy = administration.CanAdminister(caller) ? null : caller.AuditName;
        var result = await userService.GetUsersAsync(page, pageSize, search, createdBy, ct, userType);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUser(int id, CancellationToken ct)
    {
        // Users may read their own profile. Administrators may read anyone; a master agent only
        // the logins it created (auth-service does not know the agent tree).
        var caller = User.ToCogPrincipal();
        var allowed = caller.UserId == id
            || administration.CanAdminister(caller)
            || (caller.IsInRole(RoleNames.MasterAgent) && await userService.WasCreatedByAsync(id, caller.AuditName, ct));
        if (!allowed)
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
    [Authorize(Policy = UserAdministrationPolicies.CreateOrList)]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var result = await userService.CreateUserAsync(request, User.ToCogPrincipal(), ct, AuditName());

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
        var assignedBy = AuditName();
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
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveRole(int id, int roleId, CancellationToken ct)
    {
        var result = await userService.RemoveRoleAsync(id, roleId, ct);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>Profile, active flag and (optionally) the full role list.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = UserAdministrationPolicies.Administer)]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateUser(int id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        var result = await userService.UpdateUserAsync(id, request, AuditName(), ct);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>Replaces the roles only; profile fields are left as they are.</summary>
    [HttpPut("{id:int}/roles")]
    [Authorize(Policy = UserAdministrationPolicies.Administer)]
    [ProducesResponseType(typeof(UserInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetRoles(int id, [FromBody] SetRolesRequest request, CancellationToken ct)
    {
        var result = await userService.SetRolesAsync(id, request.RoleIds!, AuditName(), ct);
        return result.IsSuccess ? Ok(result.Value) : Failure(result.Error, result.ErrorCode);
    }

    /// <summary>Administrator sets a new password; every session of the user ends.</summary>
    [HttpPost("{id:int}/reset-password")]
    [Authorize(Policy = UserAdministrationPolicies.Administer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResetPassword(int id, [FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        var result = await userService.ResetPasswordAsync(id, request, AuditName(), ct);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = UserAdministrationPolicies.Administer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeactivateUser(int id, CancellationToken ct)
    {
        var result = await userService.DeactivateUserAsync(id, ct);
        return result.IsSuccess ? NoContent() : Failure(result.Error, result.ErrorCode);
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

    private string AuditName() =>
        ActingUser.ResolveAuditName(User.ToCogPrincipal(), Request.Headers[ActingUser.HeaderName].FirstOrDefault());

    private IActionResult Failure(string? error, string? errorCode) => errorCode switch
    {
        "NOT_FOUND"  => NotFound(),
        "LAST_ADMIN" => Conflict(new ProblemDetails { Title = error, Detail = errorCode, Status = 409 }),
        _            => BadRequest(new ProblemDetails { Title = error, Detail = errorCode })
    };
}
