namespace KymWantsAPI.Application.DTOs
{
    public record ConciergeRecommendRequestDto(string Prompt);

    public record ConciergeRecommendResponseDto(
        string Answer,
        List<Guid> RecommendedDishIds,
        List<DishResponseDto> RecommendedDishes,
        int TokensUsed
    );

    public record GenerateCollectionRequestDto(string Prompt, int DishCount = 8);

    public record GeneratedDishPreviewDto(
        string Name,
        int CategoryId,
        string? Description,
        short? PriceTier,
        int? PrepMinutes,
        List<string> Tags
    );

    public record GenerateCollectionResponseDto(
        string CollectionName,
        List<GeneratedDishPreviewDto> Dishes,
        int TokensUsed
    );
}
