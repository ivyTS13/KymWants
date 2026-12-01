namespace KymWantsAPI.Application.DTOs
{
    public record SpinRoomParticipantDto(
        string ParticipantId,
        string DisplayName,
        bool IsHost,
        bool IsOnline
    );

    public record PendingJoinRequestDto(
        string RequestId,
        string DisplayName,
        DateTime RequestedAtUtc
    );

    public record SpinRoomDishVoteDto(
        Guid DishId,
        string Name,
        string CategoryName,
        string? ProfileImageUrl,
        int Votes,
        List<string> VotedBy
    );

    public record SpinRoomResultDto(
        Guid WinningDishId,
        string WinningDishName,
        string? WinningCategoryName,
        string? WinningImageUrl,
        int VoteCount,
        bool WasTieBreaker,
        DateTime FinalizedAtUtc
    );

    public record SpinRoomSnapshotDto(
        string RoomCode,
        Guid CollectionId,
        string CollectionName,
        string HostName,
        bool HostOnline,
        List<SpinRoomParticipantDto> Participants,
        List<SpinRoomDishVoteDto> Dishes,
        SpinRoomResultDto? Result,
        DateTime ExpiresAtUtc,
        List<PendingJoinRequestDto>? PendingRequests = null,
        string? Passcode = null
    );

    public record JoinRoomResponseDto(
        string Status,
        string RoomCode,
        string? RequestId = null,
        SpinRoomSnapshotDto? Snapshot = null
    );

    public record JoinDecisionResultDto(
        string RoomCode,
        string TargetConnectionId,
        bool Approved,
        SpinRoomSnapshotDto? GuestSnapshot,
        SpinRoomSnapshotDto HostSnapshot
    );
}
