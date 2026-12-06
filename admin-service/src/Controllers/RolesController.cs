using AdminService.Models;
using AdminService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace AdminService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "CanManageRoles")]
public class RolesController(IRoleService roleService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoleDto>>> GetRoles(CancellationToken ct = default)
    {
        var result = await roleService.GetRolesAsync(ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RoleDto>> GetRole(int id, CancellationToken ct = default)
    {
        var result = await roleService.GetRoleAsync(id, ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpGet("permissions")]
    public async Task<ActionResult<IReadOnlyList<PermissionDto>>> GetPermissions(CancellationToken ct = default)
    {
        var result = await roleService.GetPermissionsAsync(ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpPost]
    public async Task<ActionResult<RoleDto>> CreateRole(
        [FromBody] CreateRoleRequest request, CancellationToken ct = default)
    {
        var result = await roleService.CreateRoleAsync(request, GetCurrentUserId(), ct);
        if (!result.IsSuccess)
            return this.ErrorResult(result.Error, result.ErrorCode);

        return CreatedAtAction(nameof(GetRole), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<RoleDto>> UpdateRole(
        int id, [FromBody] UpdateRoleRequest request, CancellationToken ct = default)
    {
        var result = await roleService.UpdateRoleAsync(id, request, GetCurrentUserId(), ct);
        return result.IsSuccess ? Ok(result.Value) : this.ErrorResult(result.Error, result.ErrorCode);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteRole(int id, CancellationToken ct = default)
    {
        var result = await roleService.DeleteRoleAsync(id, GetCurrentUserId(), ct);
        return result.IsSuccess ? NoContent() : this.ErrorResult(result.Error, result.ErrorCode);
    }

    private int GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? User.FindFirst("sub")?.Value;
        return int.TryParse(claim, out var id) ? id : 0;
    }
}
