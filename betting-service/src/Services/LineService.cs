using AutoMapper;
using BettingService.Data;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using BettingService.Entities;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

public class LineService(
    BettingDbContext db,
    IMapper mapper,
    IAccountsDirectoryClient directory,
    IShadeAccessService shadeAccess,
    ICurrentPrincipalAccessor principalAccessor,
    ILogger<LineService> logger) : ILineService
{
    private string CallerName => principalAccessor.Current.AuditName;

    private static Result? Refusal(ShadeAccess access, string what) => access switch
    {
        ShadeAccess.Allowed     => null,
        ShadeAccess.Unavailable => Result.Failure("accounts-service is unavailable; please retry.", "ACCOUNTS_UNAVAILABLE"),
        _                       => Result.Failure($"You may not {what} this agent.", "FORBIDDEN")
    };

    /// <summary>
    /// The posted lines, or with <paramref name="agentId"/> the lines its customers are offered:
    /// the shade of the nearest agent from it up to the master agent (<see cref="WagerPricing.ForAgent(LineSet, IReadOnlyList{int})"/>).
    /// </summary>
    public async Task<Result<LineSetResponse>> GetLinesByGamePeriodAsync(int gamePeriodId, int? agentId, CancellationToken ct)
    {
        List<int> agentChain = [];
        if (agentId is { } agent)
        {
            if (Refusal(await shadeAccess.CanSeeAgentLinesAsync(agent, ct), "see the lines of") is { } refused)
                return Result<LineSetResponse>.Failure(refused.Error!, refused.ErrorCode!);
            var chain = await WagerService.AgentChainAsync(directory, agent, ct);
            if (chain is null)
                return Result<LineSetResponse>.Failure("accounts-service is unavailable; please retry.", "ACCOUNTS_UNAVAILABLE");
            agentChain = chain;
        }

        var lineSet = await db.LineSets
            .AsNoTracking()
            .Include(l => l.Shades.Where(s => agentChain.Contains(s.AgentId)))
            .FirstOrDefaultAsync(l => l.GamePeriodId == gamePeriodId, ct);

        if (lineSet is null) return Result<LineSetResponse>.Failure("Lines not found", "NOT_FOUND");
        var offered = agentId is not null ? WagerPricing.ForAgent(lineSet, agentChain) : lineSet;
        return Result<LineSetResponse>.Success(mapper.Map<LineSetResponse>(offered));
    }

    public async Task<Result<LineSetResponse>> SetSpreadAsync(
        int gamePeriodId, SetSpreadRequest request, CancellationToken ct)
    {
        var open = await OpenLineSetAsync(gamePeriodId, ct);
        if (!open.IsSuccess) return Result<LineSetResponse>.Failure(open.Error!, open.ErrorCode!);
        var lineSet = open.Value!;
        lineSet.Spread = request.Spread;
        lineSet.SpreadJuice = request.Juice;
        lineSet.OfferingSpread = true;
        lineSet.LastModified = DateTime.UtcNow;

        if (!await TrySaveLinesAsync(ct)) return PeriodNotFound(gamePeriodId);
        logger.LogInformation("Spread set on period {GamePeriodId}: {Spread} ({Juice})", gamePeriodId, request.Spread, request.Juice);
        return Result<LineSetResponse>.Success(mapper.Map<LineSetResponse>(lineSet));
    }

    public async Task<Result<LineSetResponse>> SetMoneyLineAsync(
        int gamePeriodId, SetMoneyLineRequest request, CancellationToken ct)
    {
        var open = await OpenLineSetAsync(gamePeriodId, ct);
        if (!open.IsSuccess) return Result<LineSetResponse>.Failure(open.Error!, open.ErrorCode!);
        var lineSet = open.Value!;
        lineSet.HomeMoneyLine = request.HomeMoneyLine;
        lineSet.AwayMoneyLine = request.AwayMoneyLine;
        lineSet.OfferingMoneyLine = true;
        lineSet.LastModified = DateTime.UtcNow;

        if (!await TrySaveLinesAsync(ct)) return PeriodNotFound(gamePeriodId);
        return Result<LineSetResponse>.Success(mapper.Map<LineSetResponse>(lineSet));
    }

    public async Task<Result<LineSetResponse>> SetTotalAsync(
        int gamePeriodId, SetTotalRequest request, CancellationToken ct)
    {
        var open = await OpenLineSetAsync(gamePeriodId, ct);
        if (!open.IsSuccess) return Result<LineSetResponse>.Failure(open.Error!, open.ErrorCode!);
        var lineSet = open.Value!;
        lineSet.Total = request.Total;
        lineSet.OverJuice = request.OverJuice;
        lineSet.UnderJuice = request.UnderJuice;
        lineSet.OfferingTotal = true;
        lineSet.LastModified = DateTime.UtcNow;

        if (!await TrySaveLinesAsync(ct)) return PeriodNotFound(gamePeriodId);
        return Result<LineSetResponse>.Success(mapper.Map<LineSetResponse>(lineSet));
    }

    public async Task<Result> ApplyShadeAsync(int gamePeriodId, ApplyShadeRequest request, CancellationToken ct)
    {
        if (Refusal(await shadeAccess.CanShadeAsync(request.AgentId, ct), "shade") is { } refused)
            return refused;

        var lineSet = await db.LineSets
            .Include(l => l.Shades)
            .FirstOrDefaultAsync(l => l.GamePeriodId == gamePeriodId, ct);

        if (lineSet is null) return Result.Failure("Line set not found", "NOT_FOUND");
        if (await ClosedGameRefusalAsync(gamePeriodId, ct) is { } closed)
            return Result.Failure(closed.Error!, closed.ErrorCode!);

        // Shades are per accounts-service agent (finding #20); refuse ids accounts does not know.
        var agent = await directory.GetAgentSubtreeAsync(request.AgentId, ct);
        if (agent.Outcome == DirectoryOutcome.Unavailable)
            return Result.Failure("accounts-service is unavailable; please retry.", "ACCOUNTS_UNAVAILABLE");
        if (agent.Outcome == DirectoryOutcome.NotFound)
            return Result.Failure($"Agent {request.AgentId} does not exist in accounts-service", "AGENT_NOT_FOUND");

        var shade = lineSet.Shades.FirstOrDefault(s => s.AgentId == request.AgentId);
        if (shade is null)
        {
            shade = new LineShade { LineSetId = lineSet.Id, AgentId = request.AgentId };
            lineSet.Shades.Add(shade);
        }

        shade.SpreadAdjustment = request.SpreadAdjustment;
        shade.HomeMoneyLineAdjustment = request.HomeMoneyLineAdjustment;
        shade.AwayMoneyLineAdjustment = request.AwayMoneyLineAdjustment;
        shade.TotalAdjustment = request.TotalAdjustment;

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Shade on period {GamePeriodId} for agent {AgentId} set by {Caller}: spread {Spread}, ML {Home}/{Away}, total {Total}",
            gamePeriodId, request.AgentId, CallerName, request.SpreadAdjustment, request.HomeMoneyLineAdjustment,
            request.AwayMoneyLineAdjustment, request.TotalAdjustment);
        return Result.Success();
    }

    public async Task<Result<LineShadeResponse>> GetShadeAsync(int gamePeriodId, int agentId, CancellationToken ct)
    {
        if (Refusal(await shadeAccess.CanShadeAsync(agentId, ct), "see the shades of") is { } refused)
            return Result<LineShadeResponse>.Failure(refused.Error!, refused.ErrorCode!);

        var shade = await db.LineShades
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.LineSet.GamePeriodId == gamePeriodId && s.AgentId == agentId, ct);
        return shade is null
            ? Result<LineShadeResponse>.Failure("Shade not found", "NOT_FOUND")
            : Result<LineShadeResponse>.Success(new LineShadeResponse(shade.AgentId, shade.SpreadAdjustment,
                shade.HomeMoneyLineAdjustment, shade.AwayMoneyLineAdjustment, shade.TotalAdjustment));
    }

    public async Task<Result> RemoveShadeAsync(int gamePeriodId, int agentId, CancellationToken ct)
    {
        if (Refusal(await shadeAccess.CanShadeAsync(agentId, ct), "shade") is { } refused)
            return refused;

        var shade = await db.LineShades
            .Include(s => s.LineSet)
            .FirstOrDefaultAsync(s => s.LineSet.GamePeriodId == gamePeriodId && s.AgentId == agentId, ct);

        if (shade is null) return Result.Failure("Shade not found", "NOT_FOUND");

        db.LineShades.Remove(shade);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Shade on period {GamePeriodId} for agent {AgentId} removed by {Caller}", gamePeriodId, agentId, CallerName);
        return Result.Success();
    }

    /// <summary>Games whose lines may still change: not yet started, or live (in-play lines).</summary>
    internal static bool LinesCanChange(GameStatus status) => status is GameStatus.Upcoming or GameStatus.InProgress;

    /// <summary>
    /// The period's line set (a new one for a period without lines), when its game's lines may still
    /// change. NOT_FOUND for no such period (else the insert fails on the GamePeriods foreign key: a 500);
    /// INVALID_STATE once the game is Final, Cancelled or Postponed, when a line would no longer mean anything.
    /// </summary>
    private async Task<Result<LineSet>> OpenLineSetAsync(int gamePeriodId, CancellationToken ct)
    {
        if (await ClosedGameRefusalAsync(gamePeriodId, ct) is { } refused)
            return Result<LineSet>.Failure(refused.Error!, refused.ErrorCode!);

        var lineSet = await db.LineSets.FirstOrDefaultAsync(l => l.GamePeriodId == gamePeriodId, ct);
        if (lineSet is null)
        {
            lineSet = new LineSet { GamePeriodId = gamePeriodId };
            db.LineSets.Add(lineSet);
        }
        return Result<LineSet>.Success(lineSet);
    }

    /// <summary>Null when the period exists and its game's lines may change; otherwise why not.</summary>
    private async Task<Result?> ClosedGameRefusalAsync(int gamePeriodId, CancellationToken ct)
    {
        var status = await db.GamePeriods
            .Where(p => p.Id == gamePeriodId)
            .Select(p => (GameStatus?)p.Game.Status)
            .FirstOrDefaultAsync(ct);
        if (status is null)
            return Result.Failure($"Game period {gamePeriodId} not found.", "NOT_FOUND");
        if (!LinesCanChange(status.Value))
        {
            logger.LogWarning("Line change on period {GamePeriodId} refused: the game is {Status} ({Caller})",
                gamePeriodId, status, CallerName);
            return Result.Failure($"The game is {status}: its lines can no longer change.", "INVALID_STATE");
        }
        return null;
    }

    private static Result<LineSetResponse> PeriodNotFound(int gamePeriodId) =>
        Result<LineSetResponse>.Failure($"Game period {gamePeriodId} not found.", "NOT_FOUND");

    /// <summary>False when the period was deleted after the check (the GamePeriods foreign key, SQL error 547).</summary>
    private async Task<bool> TrySaveLinesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 547 })
        {
            return false;
        }
    }
}
