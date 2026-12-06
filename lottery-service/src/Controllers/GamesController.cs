using LotteryService.Data;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LotteryService.Controllers;

[ApiController]
[Route("api/lottery/games")]
[Authorize]
public class GamesController(LotteryDbContext db, ILotteryService lotteryService) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetGames(CancellationToken ct)
    {
        var games = await db.LotteryGames
            .Where(g => g.IsActive)
            .Select(g => new LotteryGameDto(g.Id, g.Name, g.GameType, g.IsActive))
            .ToListAsync(ct);
        return Ok(games);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetGame(int id, CancellationToken ct)
    {
        var game = await db.LotteryGames.FindAsync([id], ct);
        if (game is null) return NotFound();
        return Ok(new LotteryGameDto(game.Id, game.Name, game.GameType, game.IsActive));
    }

    /// <summary>The game's drawings that can be bought now (see ILotteryService.GetAvailableDrawingsAsync).</summary>
    [HttpGet("{id:int}/drawings")]
    public async Task<IActionResult> GetDrawings(int id, CancellationToken ct) =>
        Ok(await lotteryService.GetAvailableDrawingsAsync(id, ct));
}
