namespace AuthService.Models.Responses;

public record PermissionResponse(int Id, string Name, string Category, string? Description);

public record RoleResponse(
    int Id,
    string Name,
    string? Description,
    bool IsActive,
    bool IsSystemRole,
    IReadOnlyList<PermissionResponse> Permissions,
    int UserCount);
