using AuthService.Data;
using AuthService.Extensions;
using Microsoft.EntityFrameworkCore;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateBootstrapLogger();

Log.Information("=== Auth service starting ===");

try
{
    Log.Information("[STARTUP] Creating WebApplication builder...");
    var builder = WebApplication.CreateBuilder(args);

    Log.Information("[STARTUP] Configuring Serilog from app configuration...");
    builder.Host.UseSerilog((ctx, services, config) =>
        config.ReadFrom.Configuration(ctx.Configuration)
              .ReadFrom.Services(services)
              .Enrich.FromLogContext()
              .Enrich.WithMachineName()
              .Enrich.WithThreadId()
              .WriteTo.Console(outputTemplate:
                  "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"));

    Log.Information("[STARTUP] Registering application services (DB, Redis, validators)...");
    builder.Services.AddApplicationServices(builder.Configuration);
    Log.Information("[STARTUP] AddApplicationServices complete.");

    Log.Information("[STARTUP] Registering JWT authentication...");
    builder.Services.AddJwtAuthentication(builder.Configuration, builder.Environment);
    builder.Services.AddLoginProtection(builder.Configuration);

    // Behind the ALB / ingress the client IP arrives in X-Forwarded-For. Only trust it when
    // the deployment says a proxy is in front; otherwise a client could spoof the header to
    // dodge the per-IP login rate limit.
    if (builder.Configuration.GetValue<bool>("Security:TrustForwardedHeaders"))
    {
        builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                                     | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });
    }
    Log.Information("[STARTUP] AddJwtAuthentication complete.");

    Log.Information("[STARTUP] Registering Swagger...");
    builder.Services.AddSwaggerDocumentation();
    Log.Information("[STARTUP] AddSwaggerDocumentation complete.");

    Log.Information("[STARTUP] Building WebApplication (DI container)...");
    var app = builder.Build();
    Log.Information("[STARTUP] WebApplication built successfully.");

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI();

        Log.Information("[STARTUP] Dev environment — running EF Core migrations...");
        Log.Information("[STARTUP] Connection string (masked): {Cs}",
            MaskPassword(builder.Configuration.GetConnectionString("DefaultConnection")));
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

            Log.Information("[STARTUP] Applying pending migrations (will create DB if absent)...");
            await db.Database.MigrateAsync();
            Log.Information("[STARTUP] Migrations complete.");

            // The published admin login exists only in Development (see AdminSeeding).
            await AdminSeeding.EnsureDevelopmentAdminAsync(db, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(AdminSeeding)));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[STARTUP] Migration failed — continuing startup without migration.");
        }
    }
    else
    {
        // A database migrated before the admin seed became Development-only may still have
        // the published admin login: switch it off. Then create the first administrator from
        // BootstrapAdmin:* if it is configured and there is no active administrator.
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var seedLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(AdminSeeding));
            await AdminSeeding.RetirePublishedAdminAsync(db, seedLogger);
            await AdminSeeding.BootstrapAdminAsync(db,
                app.Configuration["BootstrapAdmin:LoginName"], app.Configuration["BootstrapAdmin:Password"], seedLogger);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[STARTUP] Could not check the administrator logins — continuing startup.");
        }
    }

    Log.Information("[STARTUP] Configuring middleware pipeline...");
    if (app.Configuration.GetValue<bool>("Security:TrustForwardedHeaders"))
        app.UseForwardedHeaders();
    app.UseSerilogRequestLogging();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
    // Liveness = "the process is up". No dependency checks here: a DB/Redis blip must
    // not make Kubernetes restart every pod. Dependencies are covered by /health/ready.
    app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health/ready");
    Log.Information("[STARTUP] Middleware pipeline configured.");

    Log.Information("[STARTUP] Starting Kestrel and listening for requests...");
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Auth service terminated unexpectedly");
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}

static string MaskPassword(string? cs)
{
    if (string.IsNullOrEmpty(cs)) return "(empty)";
    return System.Text.RegularExpressions.Regex.Replace(
        cs, @"(Password|PWD)=[^;]*", "$1=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
