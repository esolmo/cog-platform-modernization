using AdminService.Models;
using AdminService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AdminService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class UsersController(IUserService userService, ICurrentCaller caller) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "CanViewUsers")]
    public async Task<ActionResult<UserPagedResult>> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await userService.GetUsersAsync(page, pageSize, search, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "CanViewUsers")]
    public async Task<ActionResult<UserDto>> GetUser(int id, CancellationToken ct = default)
    {
        var result = await userService.GetUserAsync(id, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPost]
    [Authorize(Policy = "CanManageUsers")]
    public async Task<ActionResult<UserDto>> CreateUser(
        [FromBody] CreateUserRequest request, CancellationToken ct = default)
    {
        var result = await userService.CreateUserAsync(request, caller.UserId, ct);
        if (!result.IsSuccess)
            return this.ErrorResult(result.Error, result.ErrorCode);

        return CreatedAtAction(nameof(GetUser), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "CanManageUsers")]
    public async Task<ActionResult<UserDto>> UpdateUser(
        int id, [FromBody] UpdateUserRequest request, CancellationToken ct = default)
    {
        var result = await userService.UpdateUserAsync(id, request, caller.UserId, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    // Users change their own password at auth-service (PUT /api/users/{id}/password).

    [HttpPost("{id:int}/reset-password")]
    [Authorize(Policy = "CanManageUsers")]
    public async Task<IActionResult> ResetPassword(
        int id, [FromBody] ResetPasswordRequest request, CancellationToken ct = default)
    {
        var result = await userService.ResetPasswordAsync(id, request, caller.UserId, ct);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "CanManageUsers")]
    public async Task<IActionResult> DeleteUser(int id, CancellationToken ct = default)
    {
        var result = await userService.DeleteUserAsync(id, caller.UserId, ct);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPut("{id:int}/roles")]
    [Authorize(Policy = "CanManageRoles")]
    public async Task<IActionResult> AssignRoles(
        int id, [FromBody] AssignRoleRequest request, CancellationToken ct = default)
    {
        var result = await userService.AssignRolesAsync(id, request, caller.UserId, ct);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }
}
