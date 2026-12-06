using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdminService.Common;

namespace AdminService.Services.AuthService;

/// <summary>
/// auth-service's user and role API (finding #20, phase 4b): auth-service is the only user
/// store; admin-service fronts it for admin-ui.
/// </summary>
public interface IAuthServiceClient
{
    Task<Result<AuthUserPage>> GetStaffUsersAsync(int page, int pageSize, string? search, CancellationToken ct = default);
    Task<Result<AuthUser>> GetUserAsync(int userId, CancellationToken ct = default);
    Task<Result<AuthUser>> CreateUserAsync(AuthCreateUser request, CancellationToken ct = default);
    Task<Result<AuthUser>> UpdateUserAsync(int userId, AuthUpdateUser request, CancellationToken ct = default);
    /// <summary>Replaces the roles only; auth-service keeps the profile (no lost update).</summary>
    Task<Result<AuthUser>> SetRolesAsync(int userId, IReadOnlyList<int> roleIds, CancellationToken ct = default);
    Task<Result<bool>> ResetPasswordAsync(int userId, string newPassword, CancellationToken ct = default);
    Task<Result<bool>> DeactivateUserAsync(int userId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<AuthRole>>> GetRolesAsync(CancellationToken ct = default);
    Task<Result<AuthRole>> GetRoleAsync(int roleId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<AuthPermission>>> GetPermissionsAsync(CancellationToken ct = default);
    Task<Result<AuthRole>> CreateRoleAsync(AuthCreateRole request, CancellationToken ct = default);
    Task<Result<AuthRole>> UpdateRoleAsync(int roleId, AuthUpdateRole request, CancellationToken ct = default);
    Task<Result<bool>> DeleteRoleAsync(int roleId, CancellationToken ct = default);
}

/// <summary>
/// Calls go out on the <see cref="HttpClientName"/> client: admin-service's service token
/// (<c>ServiceTokenHandler</c>) plus the acting administrator's login (<see cref="ActingUserHandler"/>),
/// which auth-service records as "alice via AdminService".
/// </summary>
public sealed partial class AuthServiceClient(IHttpClientFactory httpClientFactory, ILogger<AuthServiceClient> logger)
    : IAuthServiceClient
{
    public const string HttpClientName = "auth-service";

    public Task<Result<AuthUserPage>> GetStaffUsersAsync(int page, int pageSize, string? search, CancellationToken ct = default)
    {
        var query = $"/api/users?userType={AuthUserTypes.Employee}&page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
            query += $"&search={Uri.EscapeDataString(search.Trim())}";
        return SendAsync<AuthUserPage>(HttpMethod.Get, query, body: null, ct);
    }

    public Task<Result<AuthUser>> GetUserAsync(int userId, CancellationToken ct = default) =>
        SendAsync<AuthUser>(HttpMethod.Get, $"/api/users/{userId}", null, ct);

    public Task<Result<AuthUser>> CreateUserAsync(AuthCreateUser request, CancellationToken ct = default) =>
        SendAsync<AuthUser>(HttpMethod.Post, "/api/users", request, ct);

    public Task<Result<AuthUser>> UpdateUserAsync(int userId, AuthUpdateUser request, CancellationToken ct = default) =>
        SendAsync<AuthUser>(HttpMethod.Put, $"/api/users/{userId}", request, ct);

    public Task<Result<AuthUser>> SetRolesAsync(int userId, IReadOnlyList<int> roleIds, CancellationToken ct = default) =>
        SendAsync<AuthUser>(HttpMethod.Put, $"/api/users/{userId}/roles", new { roleIds }, ct);

    public Task<Result<bool>> ResetPasswordAsync(int userId, string newPassword, CancellationToken ct = default) =>
        SendAsync<bool>(HttpMethod.Post, $"/api/users/{userId}/reset-password", new { newPassword }, ct);

    public Task<Result<bool>> DeactivateUserAsync(int userId, CancellationToken ct = default) =>
        SendAsync<bool>(HttpMethod.Delete, $"/api/users/{userId}", null, ct);

    public Task<Result<IReadOnlyList<AuthRole>>> GetRolesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<AuthRole>>(HttpMethod.Get, "/api/roles", null, ct);

    public Task<Result<AuthRole>> GetRoleAsync(int roleId, CancellationToken ct = default) =>
        SendAsync<AuthRole>(HttpMethod.Get, $"/api/roles/{roleId}", null, ct);

    public Task<Result<IReadOnlyList<AuthPermission>>> GetPermissionsAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<AuthPermission>>(HttpMethod.Get, "/api/permissions", null, ct);

    public Task<Result<AuthRole>> CreateRoleAsync(AuthCreateRole request, CancellationToken ct = default) =>
        SendAsync<AuthRole>(HttpMethod.Post, "/api/roles", request, ct);

    public Task<Result<AuthRole>> UpdateRoleAsync(int roleId, AuthUpdateRole request, CancellationToken ct = default) =>
        SendAsync<AuthRole>(HttpMethod.Put, $"/api/roles/{roleId}", request, ct);

    public Task<Result<bool>> DeleteRoleAsync(int roleId, CancellationToken ct = default) =>
        SendAsync<bool>(HttpMethod.Delete, $"/api/roles/{roleId}", null, ct);

    /// <summary>
    /// Sends one request. A <see cref="bool"/> result means "no body expected" (204).
    /// Failures become <see cref="Result{T}"/> errors (<see cref="AuthErrorCodes"/>); nothing throws
    /// except cancellation by the caller.
    /// </summary>
    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
                request.Content = JsonContent.Create(body, body.GetType());

            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                if (typeof(T) == typeof(bool))
                    return Result<T>.Success((T)(object)true);

                var value = await response.Content.ReadFromJsonAsync<T>(ct);
                return value is null
                    ? Unavailable<T>(method, path, "empty response body")
                    : Result<T>.Success(value);
            }

            return await FailureAsync<T>(method, path, response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return Unavailable<T>(method, path, ex.Message, ex);
        }
    }

    private async Task<Result<T>> FailureAsync<T>(HttpMethod method, string path, HttpResponseMessage response, CancellationToken ct)
    {
        var (title, detail, validation) = await ReadProblemAsync(response, ct);
        var status = response.StatusCode;

        switch (status)
        {
            case HttpStatusCode.NotFound:
                return Result<T>.Failure(title ?? "Not found.", AuthErrorCodes.NotFound);

            case HttpStatusCode.BadRequest or HttpStatusCode.Conflict:
            {
                var code = detail is not null && ErrorCode().IsMatch(detail)
                    ? detail
                    : status == HttpStatusCode.Conflict ? "CONFLICT" : AuthErrorCodes.InvalidRequest;
                var message = validation.Count > 0 ? string.Join(" ", validation) : title ?? "The request was rejected.";
                return Result<T>.Failure(message, code);
            }

            case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                logger.LogError(
                    "auth-service refused admin-service ({Status}) on {Method} {Path}: check the shared signing key and " +
                    "Security:UserAdministration:TrustedServices in auth-service", (int)status, method, path);
                return Result<T>.Failure("auth-service refused the request.", AuthErrorCodes.Rejected);

            default:
                return Unavailable<T>(method, path, $"status {(int)status}");
        }
    }

    private Result<T> Unavailable<T>(HttpMethod method, string path, string reason, Exception? exception = null)
    {
        logger.LogWarning(exception, "auth-service unavailable on {Method} {Path}: {Reason}", method, path, reason);
        return Result<T>.Failure("The user directory (auth-service) is unavailable. Try again shortly.", AuthErrorCodes.Unavailable);
    }

    /// <summary>ProblemDetails title/detail and, for validation problems, the error messages.</summary>
    private static async Task<(string? Title, string? Detail, List<string> Validation)> ReadProblemAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        var validation = new List<string>();
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(text))
                return (null, null, validation);

            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, null, validation);

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (var field in errors.EnumerateObject())
                    if (field.Value.ValueKind == JsonValueKind.Array)
                        validation.AddRange(field.Value.EnumerateArray().Select(e => e.GetString()).OfType<string>());

            return (StringOrNull(root, "title"), StringOrNull(root, "detail"), validation);
        }
        catch (JsonException)
        {
            return (null, null, validation);
        }
    }

    private static string? StringOrNull(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>auth-service puts its error code (UPPER_SNAKE) in ProblemDetails.detail.</summary>
    [GeneratedRegex("^[A-Z][A-Z0-9_]*$")]
    private static partial Regex ErrorCode();
}
