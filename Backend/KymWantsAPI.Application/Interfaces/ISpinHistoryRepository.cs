using KymWantsAPI.Domain.Models;

namespace KymWantsAPI.Application.Interfaces
{
    public interface ISpinHistoryRepository
    {
        Task<SpinHistory> AddAsync(SpinHistory entry, CancellationToken cancellationToken = default);
        Task<List<SpinHistory>> GetRecentByUserAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default);
        Task<SpinHistory?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
        Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    }
}
