using System.Security.Claims;
using AdminService.Data;
using AdminService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace AdminService.Tests.Unit;

public class AuditServiceTests
{
    [Fact]
    public async Task NamesTheCallerFromTheToken_WithoutAnAdminServiceUser()
    {
        await using var db = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "42"), new Claim("login_name", "alice"), new Claim("user_type", "Employee")], "Bearer"));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };

        await new AuditService(db, accessor).LogAsync(42, "user.create", "User", "7");

        var entry = await db.AuditLogs.SingleAsync();
        (entry.UserId, entry.Username).Should().Be((42, "alice"));
    }
}
