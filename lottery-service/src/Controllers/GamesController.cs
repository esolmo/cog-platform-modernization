using Cog.ServiceDefaults.Security;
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
public class GamesController(LotteryDbContext db, ILotteryService lotteryService, ILotteryPrizeService prizes) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetGames(CancellationToken ct)
    {
        var games = await db.LotteryGames
            .Where(g => g.IsActive)
            .Select(g => new LotteryGameDto(g.Id, g.Name, g.GameType, g.IsActive, g.StraightPrizeMultiplier, g.BoxedPrizeMultiplier))
            .ToListAsync(ct);
        return Ok(games);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetGame(int id, CancellationToken ct)
    {
        var game = await db.LotteryGames.FindAsync([id], ct);
        if (game is null) return NotFound();
        return Ok(new LotteryGameDto(game.Id, game.Name, game.GameType, game.IsActive, game.StraightPrizeMultiplier, game.BoxedPrizeMultiplier));
    }

    /// <summary>The game's drawings that can be bought now (see ILotteryService.GetAvailableDrawingsAsync).</summary>
    [HttpGet("{id:int}/drawings")]
    public async Task<IActionResult> GetDrawings(int id, CancellationToken ct) =>
        Ok(await lotteryService.GetAvailableDrawingsAsync(id, ct));

    /// <summary>Every game's prize multipliers with who changed them last (Admin and LotteryManager).</summary>
    [HttpGet("prizes")]
    [ProducesResponseType<List<GamePrizesDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetPrizes(CancellationToken ct)
    {
        if (!CanManagePrizes(User.ToCogPrincipal())) return Forbidden();
        return Ok(await prizes.GetPrizesAsync(ct));
    }

    /// <summary>
    /// Sets what the game pays per unit staked (Admin and LotteryManager). Tickets already sold
    /// keep the prize stored when they were bought.
    /// </summary>
    [HttpPut("{id:int}/prizes")]
    [ProducesResponseType<GamePrizesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdatePrizes(int id, [FromBody] UpdatePrizesRequest request, CancellationToken ct)
    {
        var caller = User.ToCogPrincipal();
        if (!CanManagePrizes(caller)) return Forbidden();

        var result = await prizes.UpdatePrizesAsync(id, request, caller.AuditName, ct);
        if (result.IsSuccess) return Ok(result.Value);

        var body = new { error = result.Error, code = result.ErrorCode };
        return result.ErrorCode == "NOT_FOUND" ? NotFound(body) : BadRequest(body);
    }

    private static bool CanManagePrizes(CogPrincipal caller) =>
        caller.HasUnrestrictedAccess || caller.IsInRole(CogRoles.LotteryManager);

    private ObjectResult Forbidden() =>
        Problem(title: "Only Admin or LotteryManager can see and change prizes.", statusCode: StatusCodes.Status403Forbidden);
}
