namespace KymWantsAPI.Application.DTOs
{
    public record RecordSpinHistoryDto(
        Guid? DishId,
        Guid? CollectionId,
        string DishName,
        string? CategoryName = null
    );

    public record SpinHistoryItemDto(
        Guid Id,
        Guid? DishId,
        Guid? CollectionId,
        string DishName,
        string? CategoryName,
        DateTime AcceptedAtUtc
    );
}
