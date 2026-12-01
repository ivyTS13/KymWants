using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Domain.Models;
using KymWantsAPI.Infrastructure.KymContext;
using Microsoft.EntityFrameworkCore;

namespace KymWantsAPI.Infrastructure.Repositories
{
    public class SpinHistoryRepository : ISpinHistoryRepository
    {
        private readonly KymWantsDBContext _context;

        public SpinHistoryRepository(KymWantsDBContext context)
        {
            _context = context;
        }

        public async Task<SpinHistory> AddAsync(SpinHistory entry, CancellationToken cancellationToken = default)
        {
            _context.SpinHistories.Add(entry);
            await _context.SaveChangesAsync(cancellationToken);
            return entry;
        }

        public async Task<List<SpinHistory>> GetRecentByUserAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default)
        {
            return await _context.SpinHistories
                .AsNoTracking()
                .Where(sh => sh.UserId == userId)
                .OrderByDescending(sh => sh.AcceptedAtUtc)
                .Take(limit)
                .ToListAsync(cancellationToken);
        }

        public async Task<SpinHistory?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            return await _context.SpinHistories
                .AsNoTracking()
                .FirstOrDefaultAsync(sh => sh.Id == id, cancellationToken);
        }

        public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        {
            await _context.SpinHistories
                .Where(sh => sh.Id == id)
                .ExecuteDeleteAsync(cancellationToken);
        }
    }
}
