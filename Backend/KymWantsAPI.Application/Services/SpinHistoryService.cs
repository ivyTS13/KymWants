using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Domain.Models;

namespace KymWantsAPI.Application.Services
{
    public class SpinHistoryService : ISpinHistoryService
    {
        private readonly ISpinHistoryRepository _repository;
        private readonly IValidator<RecordSpinHistoryDto> _validator;

        public SpinHistoryService(
            ISpinHistoryRepository repository,
            IValidator<RecordSpinHistoryDto> validator)
        {
            _repository = repository;
            _validator = validator;
        }

        public async Task<SpinHistoryItemDto> RecordAsync(RecordSpinHistoryDto dto, Guid userId, CancellationToken cancellationToken = default)
        {
            await _validator.ValidateAndThrowAsync(dto, cancellationToken);

            var entry = new SpinHistory
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                DishId = dto.DishId,
                CollectionId = dto.CollectionId,
                DishName = dto.DishName.Trim(),
                CategoryName = string.IsNullOrWhiteSpace(dto.CategoryName) ? null : dto.CategoryName.Trim(),
                AcceptedAtUtc = DateTime.UtcNow
            };

            var saved = await _repository.AddAsync(entry, cancellationToken);

            return new SpinHistoryItemDto(
                saved.Id,
                saved.DishId,
                saved.CollectionId,
                saved.DishName,
                saved.CategoryName,
                saved.AcceptedAtUtc);
        }

        public async Task<List<SpinHistoryItemDto>> GetMyHistoryAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default)
        {
            var clampedLimit = Math.Clamp(limit, 1, 50);
            var entries = await _repository.GetRecentByUserAsync(userId, clampedLimit, cancellationToken);

            return entries.Select(e => new SpinHistoryItemDto(
                e.Id,
                e.DishId,
                e.CollectionId,
                e.DishName,
                e.CategoryName,
                e.AcceptedAtUtc)).ToList();
        }

        public async Task DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetByIdAsync(id, cancellationToken);
            if (existing == null)
            {
                throw new NotFoundException("Spin history entry not found.");
            }

            if (existing.UserId != userId)
            {
                throw new ForbiddenException("You can only delete your own spin history.");
            }

            await _repository.DeleteAsync(id, cancellationToken);
        }
    }
}
