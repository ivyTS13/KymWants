namespace KymWantsAPI.Application.DTOs
{
    public record CollectionResponseDto(
        Guid Id,
        string Name,
        bool IsShared,
        string UserName,
        List<DishResponseDto> Dishes
    );

    public record CreateCollectionDto(
        string Name,
        bool? IsShared
    );

    public record UpdateCollectionDto(
        string Name,
        bool? IsShared
    );

    public record BulkDishItemDto(
        string Name,
        int CategoryId = 1,
        string? Description = null,
        short? PriceTier = null,
        int? PrepMinutes = null,
        List<string>? Tags = null
    );

    public record CreateCollectionFromListDto(
        string Name,
        bool? IsShared,
        List<BulkDishItemDto> Dishes
    );
}
