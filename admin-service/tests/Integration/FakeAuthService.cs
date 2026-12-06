using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cog.ServiceDefaults.Security;

namespace AdminService.Tests.Integration;

/// <summary>
/// Just enough of auth-service's user and role API for the facade's integration tests: it
/// stores users in memory, answers in auth-service's JSON shape and records each call (path,
/// body, bearer token, acting user). The real auth-service is exercised by the E2E suite.
/// </summary>
public sealed partial class FakeAuthService : HttpMessageHandler
{
    public sealed record Call(HttpMethod Method, string PathAndQuery, string? Body, string? BearerToken, string? ActingUser);

    public sealed class User
    {
        public int Id { get; init; }
        public required string LoginName { get; init; }
        public string? Email { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string UserType { get; init; } = "Employee";
        public bool IsActive { get; set; } = true;
        public string? MaxLevel { get; set; }
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
        public DateTime? LastLoginAt { get; init; }
        public List<string> Roles { get; set; } = [];
    }

    private static readonly Dictionary<int, string> RoleNames = new() { [5] = "Admin", [13] = "Cashier" };
    private int _nextId = 100;

    public ConcurrentDictionary<int, User> Users { get; } = new();
    public ConcurrentQueue<Call> CallLog { get; } = new();
    public IReadOnlyList<Call> Calls => CallLog.ToList();
    public bool IsDown { get; set; }

    public void Reset()
    {
        Users.Clear();
        CallLog.Clear();
        IsDown = false;
    }

    public int AddUser(string loginName, string[]? roles = null, string userType = "Employee")
    {
        var id = Interlocked.Increment(ref _nextId);
        Users[id] = new User { Id = id, LoginName = loginName, Email = $"{loginName}@cog.test", UserType = userType, Roles = [.. roles ?? []] };
        return id;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        CallLog.Enqueue(new Call(request.Method, request.RequestUri!.PathAndQuery, body,
            request.Headers.Authorization?.Parameter,
            request.Headers.TryGetValues(ActingUser.HeaderName, out var acting) ? acting.Single() : null));

        if (IsDown)
            throw new HttpRequestException("connection refused");

        var path = request.RequestUri.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);

        if (request.Method == HttpMethod.Get && path == "/api/users")
        {
            var items = Users.Values
                .Where(u => query["userType"] is not { } type || u.UserType == type)
                .Where(u => query["search"] is not { } term || u.LoginName.Contains(term))
                .OrderBy(u => u.LoginName).ToList();
            return Json(HttpStatusCode.OK, new { items, totalCount = items.Count, page = 1, pageSize = 20 });
        }

        if (request.Method == HttpMethod.Post && path == "/api/users")
        {
            var create = JsonDocument.Parse(body!).RootElement;
            var login = create.GetProperty("loginName").GetString()!;
            if (Users.Values.Any(u => u.LoginName == login))
                return Json(HttpStatusCode.BadRequest, new { title = "Login name already in use", detail = "DUPLICATE_LOGIN" });

            var id = AddUser(login, RoleIdsToNames(create), create.GetProperty("userType").GetString()!);
            var user = Users[id];
            user.MaxLevel = create.GetProperty("maxLevel").GetString();
            return Json(HttpStatusCode.Created, user);
        }

        if (request.Method == HttpMethod.Put && UserRolesPath().Match(path) is { Success: true } rolesMatch)
        {
            if (!Users.TryGetValue(int.Parse(rolesMatch.Groups[1].Value), out var target))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            target.Roles = [.. RoleIdsToNames(JsonDocument.Parse(body!).RootElement)];
            return Json(HttpStatusCode.OK, target);
        }

        if (UserPath().Match(path) is { Success: true } match)
        {
            var id = int.Parse(match.Groups[1].Value);
            if (!Users.TryGetValue(id, out var user))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (request.Method == HttpMethod.Get)
                return Json(HttpStatusCode.OK, user);

            if (request.Method == HttpMethod.Put)
            {
                var update = JsonDocument.Parse(body!).RootElement;
                user.Email = update.GetProperty("email").GetString();
                user.FirstName = update.GetProperty("firstName").GetString();
                user.LastName = update.GetProperty("lastName").GetString();
                user.MaxLevel = update.GetProperty("maxLevel").GetString();
                user.IsActive = update.GetProperty("isActive").GetBoolean();
                if (update.GetProperty("roleIds").ValueKind == JsonValueKind.Array)
                    user.Roles = [.. RoleIdsToNames(update)];
                return Json(HttpStatusCode.OK, user);
            }
        }

        if (request.Method == HttpMethod.Get && path == "/api/roles")
            return Json(HttpStatusCode.OK, RoleNames.Select(r => new
            {
                id = r.Key, name = r.Value, description = (string?)null, isActive = true,
                isSystemRole = r.Key == 5, permissions = Array.Empty<object>(), userCount = 0
            }));

        return new HttpResponseMessage(HttpStatusCode.NotImplemented);
    }

    private static string[] RoleIdsToNames(JsonElement request) =>
        request.GetProperty("roleIds").EnumerateArray().Select(e => RoleNames[e.GetInt32()]).ToArray();

    private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
        new(status) { Content = JsonContent.Create(value, value.GetType(), options: new JsonSerializerOptions(JsonSerializerDefaults.Web)) };

    [GeneratedRegex(@"^/api/users/(\d+)$")]
    private static partial Regex UserPath();

    [GeneratedRegex(@"^/api/users/(\d+)/roles$")]
    private static partial Regex UserRolesPath();
}
