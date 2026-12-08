using AdminService.Data;
using AdminService.Security;
using AdminService.Services;
using AdminService.Services.AuthService;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Serilog;
using System.Text.Json.Serialization;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateBootstrapLogger();

Log.Information("=== {ServiceName} service starting ===", "Admin");

try
{
    Log.Information("[STARTUP] Creating WebApplication builder...");
    var builder = WebApplication.CreateBuilder(args);

    Log.Information("[STARTUP] Configuring Serilog from app configuration...");
    builder.Host.UseSerilog((ctx, services, cfg) =>
        cfg.ReadFrom.Configuration(ctx.Configuration)
           .ReadFrom.Services(services)
           .Enrich.FromLogContext()
           .WriteTo.Console(outputTemplate:
               "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
           .WriteTo.File("logs/admin-.log", rollingInterval: RollingInterval.Day));

    Log.Information("[STARTUP] Registering services...");

    builder.Services.AddControllers()
        .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo { Title = "COG Admin Service", Version = "v1" });
        c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT"
        });
        c.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
                Array.Empty<string>()
            }
        });
    });

    builder.Services.AddDbContext<AdminDbContext>(options =>
        options.UseSqlServer(
            builder.Configuration.GetConnectionString("DefaultConnection"),
            sql => sql.EnableRetryOnFailure(maxRetryCount: 5))
        .ConfigureWarnings(w =>
            w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

    // Shared JWT setup (review finding #1): no fallback key outside Development, and it
    // registers the service-token handler used to call auth-service below.
    builder.Services.AddCogJwtAuthentication(builder.Configuration, builder.Environment);

    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy("CanViewUsers",       policy => policy.RequireClaim("permission", "Users.Manage",  "Roles.Manage"));
        options.AddPolicy("CanManageUsers",     policy => policy.RequireClaim("permission", "Users.Manage"));
        options.AddPolicy("CanManageRoles",     policy => policy.RequireClaim("permission", "Roles.Manage"));
        options.AddPolicy("CanViewConfig",      policy => policy.RequireClaim("permission", "System.Config"));
        options.AddPolicy("CanEditConfig",      policy => policy.RequireClaim("permission", "System.Config"));
        options.AddPolicy("CanViewAuditLogs",   policy => policy.RequireClaim("permission", "Users.Manage",  "System.Config"));
    });

    builder.Services.AddHttpContextAccessor();
    // Users, roles and permissions live in auth-service (finding #20, phase 4b). Calls carry
    // admin-service's own short-lived service token (review finding #6: no stored admin
    // password) and name the acting administrator for auth-service's audit columns.
    builder.Services.AddTransient<ActingUserHandler>();
    builder.Services.AddHttpClient(AuthServiceClient.HttpClientName, client =>
    {
        client.BaseAddress = new Uri(
            builder.Configuration["Services:AuthService:BaseUrl"] ?? "http://localhost:5010");
        client.Timeout = TimeSpan.FromSeconds(15);
    })
    .AddHttpMessageHandler<ServiceTokenHandler>()
    .AddHttpMessageHandler<ActingUserHandler>();
    builder.Services.AddSingleton<IAuthServiceClient, AuthServiceClient>();
    builder.Services.AddScoped<ICurrentCaller, CurrentCaller>();
    builder.Services.AddScoped<GrantGuard>();
    builder.Services.AddScoped<IUserService, UserService>();
    builder.Services.AddScoped<IRoleService, RoleService>();
    builder.Services.AddScoped<ISystemConfigService, SystemConfigService>();
    builder.Services.AddScoped<IAuditService, AuditService>();

    // Values marked IsEncrypted are stored AES-GCM encrypted under ConfigEncryption:Key (kept outside the database).
    builder.Services.AddSingleton(sp =>
    {
        var configuration = sp.GetRequiredService<IConfiguration>();
        return new ConfigValueProtector(
            configuration["ConfigEncryption:Key"],
            configuration.GetSection("ConfigEncryption:PreviousKeys").Get<string[]>(),
            sp.GetRequiredService<IHostEnvironment>());
    });
    builder.Services.AddHostedService<EncryptStoredConfigValues>();

    builder.Services.AddCors(options =>
        options.AddPolicy("AllowFrontend", policy =>
            policy.WithOrigins(
                builder.Configuration.GetSection("AllowedOrigins").Get<string[]>()
                    ?? new[] { "http://localhost:5173", "http://localhost:5175" })
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials()));

    builder.Services.AddHealthChecks()
        .AddDbContextCheck<AdminDbContext>("db");

    Log.Information("[STARTUP] Services registered.");

    Log.Information("[STARTUP] Building WebApplication...");
    var app = builder.Build();
    Log.Information("[STARTUP] WebApplication built successfully.");

    // Fail at start-up, not at the first configuration write, when the encryption key is missing or unusable.
    app.Services.GetRequiredService<ConfigValueProtector>();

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
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            Log.Information("[STARTUP] Applying pending migrations (will create DB if absent)...");
            await db.Database.MigrateAsync();
            Log.Information("[STARTUP] Migrations complete.");
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == AdminService.Migrations.DropAdminBackupTables.KeptForOneReleaseError)
        {
            // Expected for a few days after the user and role tables were moved: the database stays
            // at RetireUserAndRoleTables, which the service runs on, and the backups are kept.
            Log.Warning("[STARTUP] {Message} Startup continues.", ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[STARTUP] Migration failed — continuing startup without migration.");
        }
    }

    Log.Information("[STARTUP] Configuring middleware pipeline...");
    app.UseSerilogRequestLogging();
    app.UseCors("AllowFrontend");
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
    Log.Fatal(ex, "Admin service terminated unexpectedly");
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
