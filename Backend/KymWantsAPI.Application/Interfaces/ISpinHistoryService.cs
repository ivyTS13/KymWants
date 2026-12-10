using KymWantsAPI.Application.DTOs;

namespace KymWantsAPI.Application.Interfaces
{
    public interface ISpinHistoryService
    {
        Task<SpinHistoryItemDto> RecordAsync(RecordSpinHistoryDto dto, Guid userId, CancellationToken cancellationToken = default);
        Task<List<SpinHistoryItemDto>> GetMyHistoryAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default);
        Task DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    }
}
