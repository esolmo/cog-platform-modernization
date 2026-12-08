using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using CasinoService.Data;
using CasinoService.Entities;
using CasinoService.Services;
using Cog.ServiceDefaults.Ledger;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace CasinoService.Tests.Integration;

/// <summary>
/// Integration tests for casino-service using a real SQL Server via Testcontainers.
/// ILiveDealerClient and the accounts ledger are replaced with in-test stubs so these tests
/// don't depend on the real external Live Dealer XML API or a live accounts-service.
/// </summary>
[Collection("Casino Integration")]
public class CasinoIntegrationTests : IAsyncLifetime
{
    private const string CustomerId = "1001";

    private readonly CasinoApiFactory _factory;
    private HttpClient _client = null!;

    public CasinoIntegrationTests(CasinoApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        _factory.Dealer.Reset();
        _factory.Accounts.Reset();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateTestJwt(CustomerId));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ── /health ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HealthLive_Returns200()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── auth ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Register_NoBearerToken_Returns401()
    {
        using var anonymousClient = _factory.CreateClient();
        var response = await anonymousClient.PostAsJsonAsync("/api/casino/register",
            new { Nickname = "Anon", IpAddress = "127.0.0.1" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── POST /api/casino/register ───────────────────────────────────────────────

    [Fact]
    public async Task Register_NewPlayer_Returns200AndPersistsPlayer()
    {
        _factory.Dealer.AddPlayerResult = new LiveDealerPlayerResult(
            Success: true, CustId: CustomerId, Nickname: "Tester", Ticket: "tok-1",
            ExternalPlayerId: "ext-1001", Balance: 0, BonusBalance: 0, Playthrough: 0,
            ErrorCode: null, ErrorDescription: null);

        var response = await _client.PostAsJsonAsync("/api/casino/register",
            new { Nickname = "Tester", IpAddress = "127.0.0.1" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var player = await response.Content.ReadFromJsonAsync<PlayerResponse>();
        player!.Nickname.Should().Be("Tester");
        player.ExternalPlayerId.Should().Be("ext-1001");

        (await _factory.CountPlayersAsync(CustomerId)).Should().Be(1);
    }

    [Fact]
    public async Task Register_AlreadyRegistered_Returns400()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Existing", "ext-1001");

        var response = await _client.PostAsJsonAsync("/api/casino/register",
            new { Nickname = "Duplicate", IpAddress = "127.0.0.1" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ErrorBody>();
        body!.Code.Should().Be("ALREADY_REGISTERED");
    }

    [Fact]
    public async Task Register_ExternalProviderRejects_Returns400AndDoesNotPersist()
    {
        _factory.Dealer.AddPlayerResult = new LiveDealerPlayerResult(
            Success: false, CustId: null, Nickname: null, Ticket: null, ExternalPlayerId: null,
            Balance: 0, BonusBalance: 0, Playthrough: 0,
            ErrorCode: "201", ErrorDescription: "Display name already exists");

        var response = await _client.PostAsJsonAsync("/api/casino/register",
            new { Nickname = "Taken", IpAddress = "127.0.0.1" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ErrorBody>();
        body!.Code.Should().Be("201");
        (await _factory.CountPlayersAsync(CustomerId)).Should().Be(0);
    }

    // ── GET /api/casino/session ─────────────────────────────────────────────────

    [Fact]
    public async Task GetSession_NotRegistered_Returns404()
    {
        var response = await _client.GetAsync("/api/casino/session");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetSession_RegisteredPlayer_Returns200WithLobbyUrl()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.Dealer.LoginResult = new LiveDealerPlayerResult(
            Success: true, CustId: CustomerId, Nickname: "Tester", Ticket: "ticket-abc",
            ExternalPlayerId: "ext-1001", Balance: 100m, BonusBalance: 5m, Playthrough: 0,
            ErrorCode: null, ErrorDescription: null);

        var response = await _client.GetAsync("/api/casino/session");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();
        session!.LobbyUrl.Should().Contain("ticket-abc");
        session.CasinoBalance.Should().Be(100m);
        session.BonusBalance.Should().Be(5m);
    }

    // ── GET /api/casino/balance ─────────────────────────────────────────────────

    [Fact]
    public async Task GetBalance_NotRegistered_Returns404()
    {
        var response = await _client.GetAsync("/api/casino/balance");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetBalance_RegisteredPlayer_Returns200WithBothBalances()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.Accounts.AvailableBalance = 250m;
        _factory.Dealer.BalanceResult = new LiveDealerBalanceResult(
            Success: true, Balance: 75m, BonusBalance: 10m, ErrorCode: null, ErrorDescription: null);

        var response = await _client.GetAsync("/api/casino/balance");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var balance = await response.Content.ReadFromJsonAsync<BalanceResponse>();
        balance!.AvailableBalance.Should().Be(250m);
        balance.CasinoBalance.Should().Be(75m);
        balance.BonusBalance.Should().Be(10m);
    }

    // ── POST /api/casino/deposit ────────────────────────────────────────────────

    [Fact]
    public async Task Deposit_NotRegistered_Returns404()
    {
        var response = await _client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 50m });
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Deposit_InsufficientFunds_Returns422()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.Accounts.AvailableBalance = 20m;

        var response = await _client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 100m });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var body = await response.Content.ReadFromJsonAsync<ErrorBody>();
        body!.Code.Should().Be("INSUFFICIENT_FUNDS");
    }

    [Fact]
    public async Task Deposit_Success_Returns200AndPersistsCompletedTransaction()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.ConfigureSuccessfulTransfer(available: 500m, remainingCasinoBalance: 100m);

        var response = await _client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 100m });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var transfer = await response.Content.ReadFromJsonAsync<TransferResponseDto>();
        transfer!.Success.Should().BeTrue();
        transfer.AvailableBalance.Should().Be(400m);
        transfer.CasinoBalance.Should().Be(100m);

        var tx = await _factory.GetLatestTransactionAsync(CustomerId);
        tx.Should().NotBeNull();
        tx!.TransactionType.Should().Be(CasinoTransactionType.Deposit);
        tx.Status.Should().Be(CasinoTransactionStatus.Completed);
        tx.Amount.Should().Be(100m);
        _factory.Accounts.Debits.Should().ContainSingle().Which.Should().Be($"casino:deposit:{tx.Id}");
    }

    [Fact]
    public async Task Deposit_ExternalInitFails_RefundsAndReturns400()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.Accounts.AvailableBalance = 500m;
        _factory.Dealer.InitTransferResult = new LiveDealerTransferResult(
            Success: false, TransferReference: null, RemoteReference: null,
            ErrorCode: "500", ErrorDescription: "Provider unavailable");

        var response = await _client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 50m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var tx = await _factory.GetLatestTransactionAsync(CustomerId);
        tx!.Status.Should().Be(CasinoTransactionStatus.RolledBack);
        _factory.Accounts.Credits.Should().ContainSingle().Which.Should().Be($"casino:deposit:{tx.Id}:refund");
        _factory.Accounts.AvailableBalance.Should().Be(500m, "the debit was refunded");
    }

    [Fact]
    public async Task Deposit_ZeroAmount_Returns400ValidationError()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");

        var response = await _client.PostAsJsonAsync("/api/casino/deposit", new { Amount = 0m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── POST /api/casino/withdraw ───────────────────────────────────────────────

    [Fact]
    public async Task Withdraw_Success_Returns200AndPersistsCompletedTransaction()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.ConfigureSuccessfulTransfer(available: 50m, remainingCasinoBalance: 0m);

        var response = await _client.PostAsJsonAsync("/api/casino/withdraw", new { Amount = 100m });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var transfer = await response.Content.ReadFromJsonAsync<TransferResponseDto>();
        transfer!.Success.Should().BeTrue();

        var tx = await _factory.GetLatestTransactionAsync(CustomerId);
        tx!.TransactionType.Should().Be(CasinoTransactionType.Withdrawal);
        tx.Status.Should().Be(CasinoTransactionStatus.Completed);
        transfer.AvailableBalance.Should().Be(150m);
    }

    [Fact]
    public async Task Withdraw_ExternalConfirmFails_CreditsNothing()
    {
        await _factory.SeedPlayerAsync(CustomerId, "Tester", "ext-1001");
        _factory.Dealer.InitTransferResult = new LiveDealerTransferResult(
            Success: true, TransferReference: "tr-1", RemoteReference: "rr-1",
            ErrorCode: null, ErrorDescription: null);
        _factory.Dealer.ConfirmTransferResult = new LiveDealerTransferResult(
            Success: false, TransferReference: null, RemoteReference: null,
            ErrorCode: "502", ErrorDescription: "Confirm timed out");

        var response = await _client.PostAsJsonAsync("/api/casino/withdraw", new { Amount = 30m });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _factory.Accounts.Credits.Should().BeEmpty();
        (await _factory.GetLatestTransactionAsync(CustomerId))!.Status.Should().Be(CasinoTransactionStatus.RolledBack);
    }

    [Fact]
    public async Task Deposit_ByAgentLogin_Returns403()
    {
        using var agentClient = _factory.CreateClient();
        agentClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.GenerateTestJwt(CustomerId, userType: "Agent", role: "Agent"));

        var response = await agentClient.PostAsJsonAsync("/api/casino/deposit", new { Amount = 50m });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── DTOs matching the actual controller response shapes ───────────────────────

    private record PlayerResponse(string CustomerId, string Nickname, string ExternalPlayerId, DateTime RegisteredAt);
    private record SessionResponse(string CustomerId, string Nickname, string LobbyUrl, decimal CasinoBalance, decimal BonusBalance, decimal Playthrough);
    private record BalanceResponse(decimal AvailableBalance, decimal CasinoBalance, decimal BonusBalance);
    private record TransferResponseDto(bool Success, decimal AvailableBalance, decimal CasinoBalance, string? ErrorMessage);
    private record ErrorBody(string Error, string Code);
}

[CollectionDefinition("Casino Integration")]
public class CasinoIntegrationCollection : ICollectionFixture<CasinoApiFactory> { }

public class CasinoApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string DevJwtSecretKey = Cog.ServiceDefaults.Security.JwtSigningKeyGuard.DevelopmentSigningKey;

    private readonly MsSqlContainer _sql = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Integration_Test_P@ss1")
        .Build();

    public StubLiveDealerClient Dealer { get; } = new();
    public StubAccounts         Accounts { get; } = new();

    public async Task InitializeAsync() => await _sql.StartAsync();

    public new async Task DisposeAsync() => await _sql.DisposeAsync();

    private string GetTestConnectionString() => ConnectionStringFor("CasinoServiceTest");

    /// <summary>A connection string to another database on the same SQL Server container.</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:SecretKey", DevJwtSecretKey);
        builder.ConfigureServices(services =>
        {
            var desc = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<CasinoDbContext>));
            if (desc != null) services.Remove(desc);

            services.AddDbContext<CasinoDbContext>(o => o.UseSqlServer(GetTestConnectionString()));

            services.RemoveAll<ILiveDealerClient>();
            services.AddSingleton<ILiveDealerClient>(Dealer);

            services.RemoveAll<IAccountsLedgerClient>();
            services.RemoveAll<IAccountsBalanceClient>();
            services.AddSingleton<IAccountsLedgerClient>(Accounts);
            services.AddSingleton<IAccountsBalanceClient>(Accounts);
        });
    }

    /// <summary>
    /// Mints a JWT matching the claim shape auth-service's TokenService issues, with the
    /// "domain_id" claim CasinoController.GetCustomerId() reads.
    /// </summary>
    public string GenerateTestJwt(string customerId, string userType = "Customer", string role = "CustomerWeb")
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(DevJwtSecretKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, customerId),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("login_name", $"customer{customerId}"),
            new("user_type", userType),
            new("domain_id", customerId),
            new(ClaimTypes.Role, role),
        };

        var token = new JwtSecurityToken(
            issuer: "cog-auth-service",
            audience: "cog-services",
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task ResetDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task SeedPlayerAsync(string customerId, string nickname, string externalPlayerId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
        db.CasinoPlayers.Add(new CasinoPlayer
        {
            CustomerId = customerId,
            Nickname = nickname,
            ExternalPlayerId = externalPlayerId,
            CasinoId = 2
        });
        await db.SaveChangesAsync();
    }

    public async Task<int> CountPlayersAsync(string customerId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
        return await db.CasinoPlayers.CountAsync(p => p.CustomerId == customerId);
    }

    public async Task<CasinoTransaction?> GetLatestTransactionAsync(string customerId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasinoDbContext>();
        return await db.CasinoTransactions
            .Include(t => t.Player)
            .Where(t => t.Player.CustomerId == customerId)
            .OrderByDescending(t => t.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>Wires both stubs to complete a deposit/withdraw's full init→confirm flow successfully.</summary>
    public void ConfigureSuccessfulTransfer(decimal available, decimal remainingCasinoBalance)
    {
        Accounts.AvailableBalance = available;
        Dealer.InitTransferResult = new LiveDealerTransferResult(
            Success: true, TransferReference: "tr-ok", RemoteReference: "rr-ok",
            ErrorCode: null, ErrorDescription: null);
        Dealer.ConfirmTransferResult = new LiveDealerTransferResult(
            Success: true, TransferReference: "tr-ok", RemoteReference: "rr-ok",
            ErrorCode: null, ErrorDescription: null);
        Dealer.BalanceResult = new LiveDealerBalanceResult(
            Success: true, Balance: remainingCasinoBalance, BonusBalance: 0, ErrorCode: null, ErrorDescription: null);
    }

    public class StubLiveDealerClient : ILiveDealerClient
    {
        public LiveDealerPlayerResult AddPlayerResult { get; set; } = SuccessPlayer();
        public LiveDealerPlayerResult LoginResult { get; set; } = SuccessPlayer();
        public LiveDealerBalanceResult BalanceResult { get; set; } =
            new(true, 0, 0, null, null);
        public LiveDealerTransferResult InitTransferResult { get; set; } =
            new(true, "tr", "rr", null, null);
        public LiveDealerTransferResult ConfirmTransferResult { get; set; } =
            new(true, "tr", "rr", null, null);

        private static LiveDealerPlayerResult SuccessPlayer() =>
            new(true, "cust", "nick", "ticket", "ext", 0, 0, 0, null, null);

        public void Reset()
        {
            AddPlayerResult = SuccessPlayer();
            LoginResult = SuccessPlayer();
            BalanceResult = new LiveDealerBalanceResult(true, 0, 0, null, null);
            InitTransferResult = new LiveDealerTransferResult(true, "tr", "rr", null, null);
            ConfirmTransferResult = new LiveDealerTransferResult(true, "tr", "rr", null, null);
        }

        public Task<LiveDealerPlayerResult> AddPlayerAsync(
            string custId, string nickname, string countryCode, string ipAddress, string custSource,
            CancellationToken ct = default) => Task.FromResult(AddPlayerResult);

        public Task<LiveDealerPlayerResult> LoginAsync(
            string custId, string nickname, string ipAddress,
            CancellationToken ct = default) => Task.FromResult(LoginResult);

        public Task<LiveDealerBalanceResult> GetBalanceAsync(
            string custId, string nickname,
            CancellationToken ct = default) => Task.FromResult(BalanceResult);

        public Task<LiveDealerTransferResult> InitTransferAsync(
            string custId, decimal amount, string transferAction,
            int transferReference, string description,
            CancellationToken ct = default) => Task.FromResult(InitTransferResult);

        public Task<LiveDealerTransferResult> ConfirmTransferAsync(
            string custId, string transferAction,
            string transferReference, string remoteReference,
            bool includeConfirmation = false,
            CancellationToken ct = default) => Task.FromResult(ConfirmTransferResult);
    }

    /// <summary>In-memory accounts ledger: debits are credit-checked against AvailableBalance.</summary>
    public class StubAccounts : IAccountsLedgerClient, IAccountsBalanceClient
    {
        public decimal AvailableBalance { get; set; } = 1000m;
        public List<string> Debits { get; } = [];
        public List<string> Credits { get; } = [];

        public void Reset()
        {
            AvailableBalance = 1000m;
            Debits.Clear();
            Credits.Clear();
        }

        public Task<decimal?> GetAvailableCreditAsync(int customerId, CancellationToken ct) =>
            Task.FromResult<decimal?>(AvailableBalance);

        public Task<LedgerResult> DebitAsync(string reference, LedgerCustomer customer, decimal amount,
            LedgerEntryType type, string? description, CancellationToken ct)
        {
            if (amount > AvailableBalance)
                return Task.FromResult(new LedgerResult(LedgerOutcome.InsufficientCredit, "INSUFFICIENT_CREDIT"));
            AvailableBalance -= amount;
            Debits.Add(reference);
            return Task.FromResult(LedgerResult.Ok with { AvailableCredit = AvailableBalance });
        }

        public Task<LedgerResult> CreditAsync(string reference, LedgerCustomer customer, decimal amount,
            LedgerEntryType type, string? description, CancellationToken ct)
        {
            AvailableBalance += amount;
            Credits.Add(reference);
            return Task.FromResult(LedgerResult.Ok with { AvailableCredit = AvailableBalance });
        }

        public Task<LedgerResult> HoldAsync(string reference, LedgerCustomer customer, decimal amount, string? description, CancellationToken ct) =>
            Task.FromResult(LedgerResult.Ok);
        public Task<LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct) =>
            Task.FromResult(LedgerResult.Ok);
        public Task<LedgerResult> ReleaseAsync(string reference, CancellationToken ct) =>
            Task.FromResult(LedgerResult.Ok);
    }
}
