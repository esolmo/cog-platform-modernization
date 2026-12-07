using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;

namespace BettingService.Services;

public interface ILineService
{
    /// <summary>The posted lines, or with <paramref name="agentId"/> the lines that agent's customers are offered.</summary>
    Task<Result<LineSetResponse>> GetLinesByGamePeriodAsync(int gamePeriodId, int? agentId, CancellationToken ct);
    Task<Result<LineSetResponse>> SetSpreadAsync(int gamePeriodId, SetSpreadRequest request, CancellationToken ct);
    Task<Result<LineSetResponse>> SetMoneyLineAsync(int gamePeriodId, SetMoneyLineRequest request, CancellationToken ct);
    Task<Result<LineSetResponse>> SetTotalAsync(int gamePeriodId, SetTotalRequest request, CancellationToken ct);
    Task<Result> ApplyShadeAsync(int gamePeriodId, ApplyShadeRequest request, CancellationToken ct);
    Task<Result> RemoveShadeAsync(int gamePeriodId, int agentId, CancellationToken ct);

    /// <summary>The agent's own shade on the period (NOT_FOUND without one; inherited shades are not its own).</summary>
    Task<Result<LineShadeResponse>> GetShadeAsync(int gamePeriodId, int agentId, CancellationToken ct);
}
