using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BettingService.Data;
using BettingService.Entities;
using Microsoft.AspNetCore.Hosting;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>GET /api/games with a status: the games manager's filter, against SQL Server.</summary>
[Collection("Betting Integration")]
public class GamesListingIntegrationTests(BettingApiFactory factory) : IAsyncLifetime
{
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.GenerateTestJwt());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task SetStatusAsync(int gameId, GameStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
        await db.Games.Where(g => g.Id == gameId).ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, status));
    }

    private async Task<(int[] Ids, int Total)> ListAsync(string query)
    {
        var response = await _client.GetAsync($"/api/games{query}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var page = (await response.Content.ReadFromJsonAsync<Page>())!;
        return (page.Items.Select(g => g.Id).ToArray(), page.TotalCount);
    }

    [Fact]
    public async Task A_status_by_name_lists_those_games_across_pages_and_the_default_is_open_games()
    {
        var (open, _) = await factory.SeedGameAsync();
        var (postponedA, _) = await factory.SeedGameAsync();
        var (postponedB, _) = await factory.SeedGameAsync();
        var (final, _) = await factory.SeedGameAsync();
        await SetStatusAsync(postponedA, GameStatus.Postponed);
        await SetStatusAsync(postponedB, GameStatus.Postponed);
        await SetStatusAsync(final, GameStatus.Final);

        (await ListAsync("")).Ids.Should().Equal(open);
        (await ListAsync("?status=Final")).Ids.Should().Equal(final);

        var first = await ListAsync("?status=Postponed&page=1&pageSize=1");
        var second = await ListAsync("?status=Postponed&page=2&pageSize=1");
        first.Total.Should().Be(2);
        first.Ids.Concat(second.Ids).Should().BeEquivalentTo([postponedA, postponedB]);
    }

    [Fact]
    public async Task An_unknown_status_is_a_400_not_an_empty_list()
    {
        (await _client.GetAsync("/api/games?status=Finished")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Development_serves_the_api_description_and_documents_the_status_filter()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));

        var response = await development.CreateClient().GetAsync("/swagger/v1/swagger.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var document = await response.Content.ReadAsStringAsync();
        document.Should().Contain("/api/Games").And.Contain("\"status\"").And.Contain("\"bearer\"");
        (await _client.GetAsync("/swagger/v1/swagger.json")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record Page(List<IdOnly> Items, int TotalCount);
    private sealed record IdOnly(int Id);
}
