using KymWantsAPI.Application.DTOs;

namespace KymWantsAPI.Application.Interfaces
{
    public interface IFoodConciergeService
    {
        Task<ConciergeRecommendResponseDto> RecommendFromUserDishesAsync(
            Guid userId,
            string prompt,
            string clientKey,
            CancellationToken cancellationToken = default);

        Task<GenerateCollectionResponseDto> GenerateCollectionAsync(
            Guid userId,
            string prompt,
            int dishCount,
            string clientKey,
            CancellationToken cancellationToken = default);
    }
}
