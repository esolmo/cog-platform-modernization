using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class CogJwtAuthenticationExtensionsTests
{
    private const string Key = "a-unique-test-signing-key-that-is-long-enough-42";

    private sealed class FakeEnvironment(string name = "Production") : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "betting-service";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public List<(string Category, LogLevel Level, string Message)> Entries { get; } = [];
        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
        public void Dispose() { }

        private sealed class Logger(RecordingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => owner.Entries.Add((category, logLevel, formatter(state, exception)));
        }
    }

    private static ServiceProvider Build(
        string? hubPrefix = null, Dictionary<string, string?>? settings = null, RecordingLoggerProvider? logs = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings ?? new Dictionary<string, string?> { ["Jwt:SecretKey"] = Key })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(b => { if (logs is not null) b.AddProvider(logs); });
        services.AddCogJwtAuthentication(configuration, new FakeEnvironment(), hubPrefix);
        return services.BuildServiceProvider();
    }

    private static JwtBearerOptions BearerOptions(ServiceProvider provider) =>
        provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

    private static async Task<string?> TokenFromQuery(ServiceProvider provider, string path, string? accessToken)
    {
        var http = new DefaultHttpContext { RequestServices = provider };
        http.Request.Path = path;
        if (accessToken is not null) http.Request.QueryString = QueryString.Create("access_token", accessToken);
        var options = BearerOptions(provider);
        var context = new MessageReceivedContext(http,
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)), options);
        await options.Events.OnMessageReceived(context);
        return context.Token;
    }

    [Fact]
    public void Validates_issuer_audience_lifetime_and_signature_with_the_configured_key()
    {
        using var provider = Build(settings: new()
        {
            ["Jwt:SecretKey"] = Key, ["Jwt:Issuer"] = "issuer-x", ["Jwt:Audience"] = "audience-y",
        });

        var options = BearerOptions(provider);
        var parameters = options.TokenValidationParameters;

        options.UseSecurityTokenValidators.Should().BeTrue();
        (parameters.ValidateIssuer, parameters.ValidateAudience, parameters.ValidateLifetime, parameters.ValidateIssuerSigningKey)
            .Should().Be((true, true, true, true));
        (parameters.ValidIssuer, parameters.ValidAudience).Should().Be(("issuer-x", "audience-y"));
        parameters.ClockSkew.Should().Be(TimeSpan.FromSeconds(30));
        // Tokens without a 'kid' header still find the one key.
        parameters.IssuerSigningKeyResolver!("token", null!, null!, parameters).Should().ContainSingle()
            .Which.Should().BeSameAs(parameters.IssuerSigningKey);
        provider.GetRequiredService<IOptions<CogJwtOptions>>().Value.Issuer.Should().Be("issuer-x");
    }

    [Fact]
    public void Refuses_to_start_without_a_usable_key()
    {
        var act = () => Build(settings: new() { ["Jwt:SecretKey"] = "short" });

        act.Should().Throw<InvalidOperationException>().WithMessage("*at least 32 bytes*");
    }

    [Fact]
    public void Refuses_to_start_when_the_jwt_section_is_missing()
    {
        var act = () => Build(settings: new());

        act.Should().Throw<InvalidOperationException>().WithMessage("Jwt:SecretKey is not configured*");
    }

    [Fact]
    public async Task Accepts_a_query_string_token_only_under_the_hub_path()
    {
        using var provider = Build(hubPrefix: "/hubs");

        (await TokenFromQuery(provider, "/hubs/alerts", "from-query")).Should().Be("from-query");
        (await TokenFromQuery(provider, "/api/alerts", "from-query")).Should().BeNull();
        (await TokenFromQuery(provider, "/hubs/alerts", "")).Should().BeNull();
        (await TokenFromQuery(provider, "/hubs/alerts", null)).Should().BeNull();
    }

    [Fact]
    public async Task Never_reads_a_query_string_token_when_there_is_no_hub()
    {
        using var provider = Build();

        (await TokenFromQuery(provider, "/hubs/alerts", "from-query")).Should().BeNull();
    }

    [Fact]
    public async Task Logs_why_authentication_failed_without_the_token()
    {
        var logs = new RecordingLoggerProvider();
        using var provider = Build(logs: logs);
        var options = BearerOptions(provider);
        var context = new AuthenticationFailedContext(new DefaultHttpContext { RequestServices = provider },
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)), options)
        {
            Exception = new SecurityTokenExpiredException("IDX10223: Lifetime validation failed."),
        };

        await options.Events.OnAuthenticationFailed(context);

        logs.Entries.Should().ContainSingle(e => e.Category == "Cog.ServiceDefaults.JwtAuthentication")
            .Which.Should().Match<(string Category, LogLevel Level, string Message)>(e =>
                e.Level == LogLevel.Warning
                && e.Message.Contains(nameof(SecurityTokenExpiredException))
                && e.Message.Contains("Lifetime validation failed"));
    }

    [Fact]
    public async Task Registers_the_principal_accessor_and_a_service_token_named_after_the_application()
    {
        using var provider = Build();

        var accessor = provider.GetRequiredService<ICurrentPrincipalAccessor>();
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(CogClaimTypes.LoginName, "alice")], "Bearer")),
        };
        accessor.Current.LoginName.Should().Be("alice");

        var token = new JwtSecurityTokenHandler().ReadJwtToken(provider.GetRequiredService<IServiceTokenProvider>().GetToken());
        token.Claims.Should().Contain(c => c.Type == CogClaimTypes.LoginName && c.Value == "betting-service");

        // The handler puts that token on outgoing requests.
        var handler = provider.GetRequiredService<ServiceTokenHandler>();
        handler.InnerHandler = new EchoHandler();
        using var client = new HttpClient(handler);
        using var response = await client.GetAsync("http://accounts.test/api/x");
        response.RequestMessage!.Headers.Authorization.Should().BeEquivalentTo(
            new AuthenticationHeaderValue("Bearer", provider.GetRequiredService<IServiceTokenProvider>().GetToken()));
    }

    private sealed class EchoHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { RequestMessage = request });
    }
}
