using KymWantsAPI.Application.DTOs;

namespace KymWantsAPI.Application.Interfaces
{
    public interface ISpinRoomStore
    {
        Task<SpinRoomSnapshotDto> CreateRoomAsync(
            CollectionResponseDto collection,
            string hostConnectionId,
            string hostDisplayName,
            Guid hostUserId,
            CancellationToken cancellationToken = default);

        Task<JoinRoomResponseDto> RequestJoinAsync(
            string roomCode,
            string passcode,
            string connectionId,
            string displayName,
            Guid? authenticatedUserId = null,
            CancellationToken cancellationToken = default);

        Task<JoinDecisionResultDto> RespondToJoinRequestAsync(
            string roomCode,
            string hostConnectionId,
            Guid? hostUserId,
            string requestId,
            bool approve,
            CancellationToken cancellationToken = default);

        Task<SpinRoomSnapshotDto?> ToggleVoteAsync(
            string roomCode,
            string connectionId,
            Guid dishId,
            CancellationToken cancellationToken = default);

        Task<SpinRoomSnapshotDto?> FinalizePollAsync(
            string roomCode,
            string connectionId,
            Guid? callerUserId,
            CancellationToken cancellationToken = default);

        Task<bool> CloseRoomAsync(
            string roomCode,
            string connectionId,
            Guid? callerUserId,
            CancellationToken cancellationToken = default);

        Task<List<(string RoomCode, SpinRoomSnapshotDto HostSnapshot, SpinRoomSnapshotDto GuestSnapshot)>> RemoveConnectionAsync(
            string connectionId,
            CancellationToken cancellationToken = default);

        Task<List<string>> CleanupExpiredRoomsAsync(CancellationToken cancellationToken = default);

        Task<SpinRoomSnapshotDto?> GetRoomAsync(string roomCode, CancellationToken cancellationToken = default);

        Task<string?> GetHostConnectionIdAsync(string roomCode, CancellationToken cancellationToken = default);
    }
}
