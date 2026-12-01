using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;

namespace KymWantsAPI.Presentation.Hubs
{
    public class SpinRoomHub : Hub
    {
        private readonly ICollectionService _collectionService;
        private readonly ISpinRoomStore _roomStore;

        public SpinRoomHub(ICollectionService collectionService, ISpinRoomStore roomStore)
        {
            _collectionService = collectionService;
            _roomStore = roomStore;
        }

        public async Task<SpinRoomSnapshotDto> CreateRoom(Guid collectionId, string? hostDisplayName = null)
        {
            var userId = TryGetUserId()
                ?? throw new HubException("Authentication is required to host a spin room.");

            var collection = await _collectionService.GetByIdAsync(collectionId, userId);
            if (collection.Dishes.Count == 0)
            {
                throw new HubException("Cannot start a room with an empty collection.");
            }

            var displayName = !string.IsNullOrWhiteSpace(hostDisplayName)
                ? hostDisplayName
                : (Context.User?.FindFirst(ClaimTypes.Name)?.Value ?? "Host");

            var snapshot = await _roomStore.CreateRoomAsync(collection, Context.ConnectionId, displayName, userId);
            await Groups.AddToGroupAsync(Context.ConnectionId, snapshot.RoomCode);
            return snapshot;
        }

        public async Task<JoinRoomResponseDto> RequestJoinRoom(string roomCode, string passcode, string displayName)
        {
            try
            {
                var result = await _roomStore.RequestJoinAsync(
                    roomCode,
                    passcode,
                    Context.ConnectionId,
                    displayName,
                    TryGetUserId());

                if (result.Status == "Joined" && result.Snapshot != null)
                {
                    await Groups.AddToGroupAsync(Context.ConnectionId, result.RoomCode);
                    await Clients.GroupExcept(result.RoomCode, Context.ConnectionId)
                        .SendAsync("RoomStateUpdated", result.Snapshot with { PendingRequests = null, Passcode = null });
                    return result;
                }

                var hostConnectionId = await _roomStore.GetHostConnectionIdAsync(result.RoomCode);
                if (!string.IsNullOrEmpty(hostConnectionId))
                {
                    await Clients.Client(hostConnectionId).SendAsync("JoinRequestReceived", new
                    {
                        roomCode = result.RoomCode,
                        requestId = result.RequestId,
                        displayName = (displayName ?? string.Empty).Trim(),
                        requestedAtUtc = DateTime.UtcNow
                    });
                }

                return result;
            }
            catch (Exception ex) when (ex is ValidationException or NotFoundException or ForbiddenException or InvalidOperationException)
            {
                throw new HubException(ex.Message);
            }
        }

        public async Task<SpinRoomSnapshotDto> RespondToJoinRequest(string roomCode, string requestId, bool approve)
        {
            try
            {
                var decision = await _roomStore.RespondToJoinRequestAsync(
                    roomCode,
                    Context.ConnectionId,
                    TryGetUserId(),
                    requestId,
                    approve);

                if (decision.Approved && decision.GuestSnapshot != null)
                {
                    await Groups.AddToGroupAsync(decision.TargetConnectionId, decision.RoomCode);
                    await Clients.Client(decision.TargetConnectionId)
                        .SendAsync("JoinApproved", decision.GuestSnapshot);
                    await Clients.GroupExcept(decision.RoomCode, Context.ConnectionId)
                        .SendAsync("RoomStateUpdated", decision.GuestSnapshot);
                }
                else
                {
                    await Clients.Client(decision.TargetConnectionId)
                        .SendAsync("JoinRejected", "The host declined your request to join this room.");
                }

                return decision.HostSnapshot;
            }
            catch (Exception ex) when (ex is NotFoundException or ForbiddenException or InvalidOperationException)
            {
                throw new HubException(ex.Message);
            }
        }

        public async Task ToggleVote(string roomCode, Guid dishId)
        {
            var normalized = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
            var snapshot = await _roomStore.ToggleVoteAsync(normalized, Context.ConnectionId, dishId)
                ?? throw new HubException("You must be admitted to the room before voting.");

            await Clients.Group(snapshot.RoomCode).SendAsync("RoomStateUpdated", snapshot);
        }

        public async Task FinishPoll(string roomCode)
        {
            try
            {
                var normalized = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
                var snapshot = await _roomStore.FinalizePollAsync(normalized, Context.ConnectionId, TryGetUserId())
                    ?? throw new HubException("Room not found or has expired.");

                await Clients.Group(snapshot.RoomCode).SendAsync("PollFinished", snapshot);
            }
            catch (Exception ex) when (ex is ForbiddenException or InvalidOperationException)
            {
                throw new HubException(ex.Message);
            }
        }

        public async Task CloseRoom(string roomCode)
        {
            try
            {
                var normalized = (roomCode ?? string.Empty).Trim().ToUpperInvariant();
                var closed = await _roomStore.CloseRoomAsync(normalized, Context.ConnectionId, TryGetUserId());
                if (closed)
                {
                    await Clients.Group(normalized).SendAsync("RoomClosed", "The host closed this room.");
                }
            }
            catch (ForbiddenException ex)
            {
                throw new HubException(ex.Message);
            }
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            var updates = await _roomStore.RemoveConnectionAsync(Context.ConnectionId);
            foreach (var (code, hostSnapshot, guestSnapshot) in updates)
            {
                var hostConnId = await _roomStore.GetHostConnectionIdAsync(code);
                if (!string.IsNullOrEmpty(hostConnId))
                {
                    await Clients.Client(hostConnId).SendAsync("RoomStateUpdated", hostSnapshot);
                    await Clients.GroupExcept(code, hostConnId).SendAsync("RoomStateUpdated", guestSnapshot);
                }
                else
                {
                    await Clients.Group(code).SendAsync("RoomStateUpdated", guestSnapshot);
                }
            }

            await base.OnDisconnectedAsync(exception);
        }

        private Guid? TryGetUserId()
        {
            var claim = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                     ?? Context.User?.FindFirst("sub")?.Value;
            return Guid.TryParse(claim, out var id) ? id : null;
        }
    }
}
