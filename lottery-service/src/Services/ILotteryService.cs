using LotteryService.Common;
using LotteryService.Models;

namespace LotteryService.Services;

public interface ILotteryService
{
    Task<List<DrawingDetailDto>> GetAvailableDrawingsAsync(int gameId, CancellationToken ct = default);
    Task<Result<TicketDto>> PurchaseTicketAsync(int customerId, int agentId, PurchaseRequest request, CancellationToken ct = default);
    Task<List<TicketDto>> GetCustomerTicketsAsync(int customerId, DateTime? from, DateTime? to, CancellationToken ct = default);

    /// <summary>A ticket, restricted to <paramref name="ownerCustomerId"/>'s tickets when given.</summary>
    Task<TicketDto?> GetTicketAsync(long ticketId, int? ownerCustomerId, CancellationToken ct = default);
    List<PickEntryDto> ExpandPicks(PurchaseRequest request, decimal prizeMultiplier);
}
