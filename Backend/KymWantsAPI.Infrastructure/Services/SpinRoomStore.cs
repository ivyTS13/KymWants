using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KymWantsAPI.Infrastructure.Services
{
    public class SpinRoomStore : ISpinRoomStore
    {
        private const string RoomAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const int MaxParticipantsPerRoom = 20;
        private const int MaxPendingRequestsPerRoom = 10;
        private const int MaxFailedPasscodeAttempts = 5;
        private static readonly TimeSpan RoomMaxLifetime = TimeSpan.FromHours(2);
        private static readonly TimeSpan RoomIdleTimeout = TimeSpan.FromMinutes(20);
        private static readonly TimeSpan HostDisconnectGrace = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan EmptyRoomGrace = TimeSpan.FromMinutes(2);

        private readonly IConnectionMultiplexer _redis;
        private readonly ILogger<SpinRoomStore> _logger;
        private readonly ConcurrentDictionary<string, RoomState> _fallbackRooms = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _roomLocks = new();
        private readonly ConcurrentDictionary<string, int> _failedAttempts = new();

        public SpinRoomStore(IConnectionMultiplexer redis, ILogger<SpinRoomStore> logger)
        {
            _redis = redis;
            _logger = logger;
        }

        public async Task<SpinRoomSnapshotDto> CreateRoomAsync(
            CollectionResponseDto collection,
            string hostConnectionId,
            string hostDisplayName,
            Guid hostUserId,
            CancellationToken cancellationToken = default)
        {
            var roomCode = GenerateRoomCode();
            var passcode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            var safeName = SanitizeName(hostDisplayName, "Host");
            var now = DateTime.UtcNow;

            var state = new RoomState
            {
                RoomCode = roomCode,
                Passcode = passcode,
                PasscodeHash = HashPasscode(passcode),
                CollectionId = collection.Id,
                CollectionName = collection.Name,
                HostUserId = hostUserId,
                HostConnectionId = hostConnectionId,
                HostName = safeName,
                HostOnline = true,
                CreatedAtUtc = now,
                LastActivityAtUtc = now,
                ExpiresAtUtc = now.Add(RoomMaxLifetime),
                Dishes = collection.Dishes.Select(d => new RoomDish
                {
                    DishId = d.Id,
                    Name = d.Name,
                    CategoryName = d.CategoryName,
                    ProfileImageUrl = d.ProfileImageUrl
                }).ToList(),
                Participants = new Dictionary<string, RoomParticipant>
                {
                    [hostConnectionId] = new RoomParticipant
                    {
                        ParticipantId = Guid.NewGuid().ToString("N")[..8],
                        ConnectionId = hostConnectionId,
                        DisplayName = safeName,
                        IsHost = true,
                        IsOnline = true
                    }
                }
            };

            await SaveRoomAsync(state);
            return ToSnapshot(state, includeHostSecrets: true);
        }

        public async Task<JoinRoomResponseDto> RequestJoinAsync(
            string roomCode,
            string passcode,
            string connectionId,
            string displayName,
            Guid? authenticatedUserId = null,
            CancellationToken cancellationToken = default)
        {
            var normalizedCode = NormalizeCode(roomCode);
            if (normalizedCode.Length != 6 || !normalizedCode.All(char.IsLetterOrDigit))
            {
                throw new ValidationException("Room code must be 6 characters.");
            }

            var trimmedPasscode = (passcode ?? string.Empty).Trim();
            if (trimmedPasscode.Length != 6 || !trimmedPasscode.All(char.IsDigit))
            {
                throw new ValidationException("Passcode must be 6 digits.");
            }

            var attemptKey = $"{normalizedCode}:{connectionId}";
            if (_failedAttempts.TryGetValue(attemptKey, out var failures) && failures >= MaxFailedPasscodeAttempts)
            {
                throw new ForbiddenException("Too many invalid passcode attempts for this room.");
            }

            var gate = GetLock(normalizedCode);
            await gate.WaitAsync(cancellationToken);
            try
            {
                var state = await LoadRoomAsync(normalizedCode);
                if (state == null || IsExpired(state, DateTime.UtcNow))
                {
                    throw new NotFoundException("Spin room not found or has expired.");
                }

                if (!VerifyPasscode(trimmedPasscode, state.PasscodeHash))
                {
                    _failedAttempts.AddOrUpdate(attemptKey, 1, (_, count) => count + 1);
                    throw new ForbiddenException("Invalid room passcode.");
                }

                _failedAttempts.TryRemove(attemptKey, out _);

                var now = DateTime.UtcNow;
                state.LastActivityAtUtc = now;

                if (authenticatedUserId.HasValue && authenticatedUserId.Value == state.HostUserId)
                {
                    if (state.Participants.TryGetValue(state.HostConnectionId, out var oldHost))
                    {
                        state.Participants.Remove(state.HostConnectionId);
                        oldHost.ConnectionId = connectionId;
                        oldHost.IsOnline = true;
                        oldHost.DisplayName = SanitizeName(displayName, oldHost.DisplayName);
                        state.Participants[connectionId] = oldHost;

                        foreach (var dish in state.Dishes)
                        {
                            if (dish.VotedConnectionIds.Remove(state.HostConnectionId))
                                dish.VotedConnectionIds.Add(connectionId);
                        }
                    }
                    else
                    {
                        state.Participants[connectionId] = new RoomParticipant
                        {
                            ParticipantId = Guid.NewGuid().ToString("N")[..8],
                            ConnectionId = connectionId,
                            DisplayName = SanitizeName(displayName, state.HostName),
                            IsHost = true,
                            IsOnline = true
                        };
                    }

                    state.HostConnectionId = connectionId;
                    state.HostOnline = true;
                    state.HostDisconnectedAtUtc = null;
                    await SaveRoomAsync(state);

                    return new JoinRoomResponseDto(
                        "Joined",
                        state.RoomCode,
                        Snapshot: ToSnapshot(state, includeHostSecrets: true));
                }

                if (state.Participants.Count >= MaxParticipantsPerRoom)
                {
                    throw new InvalidOperationException("This room is currently full.");
                }

                if (state.Participants.ContainsKey(connectionId))
                {
                    return new JoinRoomResponseDto(
                        "Joined",
                        state.RoomCode,
                        Snapshot: ToSnapshot(state, includeHostSecrets: false));
                }

                var existingPending = state.PendingRequests.FirstOrDefault(r => r.ConnectionId == connectionId);
                if (existingPending != null)
                {
                    return new JoinRoomResponseDto("PendingApproval", state.RoomCode, existingPending.RequestId);
                }

                if (state.PendingRequests.Count >= MaxPendingRequestsPerRoom)
                {
                    throw new InvalidOperationException("Too many guests are waiting for approval. Please try again shortly.");
                }

                var request = new PendingJoinRequest
                {
                    RequestId = Guid.NewGuid().ToString("N")[..10],
                    ConnectionId = connectionId,
                    DisplayName = SanitizeName(displayName, $"Guest {state.Participants.Count + 1}"),
                    RequestedAtUtc = now
                };
                state.PendingRequests.Add(request);

                await SaveRoomAsync(state);
                return new JoinRoomResponseDto("PendingApproval", state.RoomCode, request.RequestId);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<JoinDecisionResultDto> RespondToJoinRequestAsync(
            string roomCode,
            string hostConnectionId,
            Guid? hostUserId,
            string requestId,
            bool approve,
            CancellationToken cancellationToken = default)
        {
            var normalizedCode = NormalizeCode(roomCode);
            var gate = GetLock(normalizedCode);
            await gate.WaitAsync(cancellationToken);
            try
            {
                var state = await LoadRoomAsync(normalizedCode)
                    ?? throw new NotFoundException("Spin room not found or has expired.");

                if (!IsHostCaller(state, hostConnectionId, hostUserId))
                {
                    throw new ForbiddenException("Only the room host can admit or decline guests.");
                }

                var request = state.PendingRequests.FirstOrDefault(r => r.RequestId == requestId)
                    ?? throw new NotFoundException("Join request not found or already handled.");

                state.PendingRequests.Remove(request);
                state.LastActivityAtUtc = DateTime.UtcNow;

                if (approve)
                {
                    if (state.Participants.Count >= MaxParticipantsPerRoom)
                    {
                        await SaveRoomAsync(state);
                        throw new InvalidOperationException("Room is already at maximum capacity.");
                    }

                    state.Participants[request.ConnectionId] = new RoomParticipant
                    {
                        ParticipantId = Guid.NewGuid().ToString("N")[..8],
                        ConnectionId = request.ConnectionId,
                        DisplayName = request.DisplayName,
                        IsHost = false,
                        IsOnline = true
                    };
                }

                await SaveRoomAsync(state);

                return new JoinDecisionResultDto(
                    state.RoomCode,
                    request.ConnectionId,
                    approve,
                    approve ? ToSnapshot(state, includeHostSecrets: false) : null,
                    ToSnapshot(state, includeHostSecrets: true));
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<SpinRoomSnapshotDto?> ToggleVoteAsync(
            string roomCode,
            string connectionId,
            Guid dishId,
            CancellationToken cancellationToken = default)
        {
            var normalizedCode = NormalizeCode(roomCode);
            var gate = GetLock(normalizedCode);
            await gate.WaitAsync(cancellationToken);
            try
            {
                var state = await LoadRoomAsync(normalizedCode);
                if (state == null || IsExpired(state, DateTime.UtcNow) || !state.Participants.ContainsKey(connectionId))
                {
                    return null;
                }

                var dish = state.Dishes.FirstOrDefault(d => d.DishId == dishId);
                if (dish == null)
                {
                    return ToSnapshot(state, includeHostSecrets: false);
                }

                if (!dish.VotedConnectionIds.Add(connectionId))
                {
                    dish.VotedConnectionIds.Remove(connectionId);
                }

                state.LastActivityAtUtc = DateTime.UtcNow;
                await SaveRoomAsync(state);
                return ToSnapshot(state, includeHostSecrets: false);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<SpinRoomSnapshotDto?> FinalizePollAsync(
            string roomCode,
            string connectionId,
            Guid? callerUserId,
            CancellationToken cancellationToken = default)
        {
            var normalizedCode = NormalizeCode(roomCode);
            var gate = GetLock(normalizedCode);
            await gate.WaitAsync(cancellationToken);
            try
            {
                var state = await LoadRoomAsync(normalizedCode);
                if (state == null || IsExpired(state, DateTime.UtcNow)) return null;

                if (!IsHostCaller(state, connectionId, callerUserId))
                {
                    throw new ForbiddenException("Only the room host can pick the final winner.");
                }

                if (state.Dishes.Count == 0)
                {
                    throw new InvalidOperationException("No dishes available in this room.");
                }

                var maxVotes = state.Dishes.Max(d => d.VotedConnectionIds.Count);
                var topCandidates = state.Dishes
                    .Where(d => d.VotedConnectionIds.Count == maxVotes)
                    .ToList();

                var winnerIndex = topCandidates.Count == 1
                    ? 0
                    : RandomNumberGenerator.GetInt32(0, topCandidates.Count);
                var winner = topCandidates[winnerIndex];

                state.Result = new SpinRoomResultDto(
                    winner.DishId,
                    winner.Name,
                    winner.CategoryName,
                    winner.ProfileImageUrl,
                    maxVotes,
                    topCandidates.Count > 1,
                    DateTime.UtcNow);
                state.LastActivityAtUtc = DateTime.UtcNow;

                await SaveRoomAsync(state);
                return ToSnapshot(state, includeHostSecrets: false);
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<bool> CloseRoomAsync(
            string roomCode,
            string connectionId,
            Guid? callerUserId,
            CancellationToken cancellationToken = default)
        {
            var normalizedCode = NormalizeCode(roomCode);
            var gate = GetLock(normalizedCode);
            await gate.WaitAsync(cancellationToken);
            try
            {
                var state = await LoadRoomAsync(normalizedCode);
                if (state == null) return false;

                if (!IsHostCaller(state, connectionId, callerUserId))
                {
                    throw new ForbiddenException("Only the room host can close this room.");
                }

                await DeleteRoomAsync(normalizedCode);
                return true;
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<List<(string RoomCode, SpinRoomSnapshotDto HostSnapshot, SpinRoomSnapshotDto GuestSnapshot)>> RemoveConnectionAsync(
            string connectionId,
            CancellationToken cancellationToken = default)
        {
            var updated = new List<(string, SpinRoomSnapshotDto, SpinRoomSnapshotDto)>();
            foreach (var code in _fallbackRooms.Keys.ToList())
            {
                var gate = GetLock(code);
                await gate.WaitAsync(cancellationToken);
                try
                {
                    var state = await LoadRoomAsync(code);
                    if (state == null) continue;

                    var changed = false;
                    if (state.PendingRequests.RemoveAll(r => r.ConnectionId == connectionId) > 0)
                    {
                        changed = true;
                    }

                    if (state.Participants.TryGetValue(connectionId, out var participant))
                    {
                        if (participant.IsHost)
                        {
                            participant.IsOnline = false;
                            state.HostOnline = false;
                            state.HostDisconnectedAtUtc = DateTime.UtcNow;
                        }
                        else
                        {
                            state.Participants.Remove(connectionId);
                            foreach (var dish in state.Dishes)
                            {
                                dish.VotedConnectionIds.Remove(connectionId);
                            }
                        }
                        changed = true;
                    }

                    if (changed)
                    {
                        state.LastActivityAtUtc = DateTime.UtcNow;
                        await SaveRoomAsync(state);
                        updated.Add((
                            code,
                            ToSnapshot(state, includeHostSecrets: true),
                            ToSnapshot(state, includeHostSecrets: false)));
                    }
                }
                finally
                {
                    gate.Release();
                }
            }

            return updated;
        }

        public async Task<List<string>> CleanupExpiredRoomsAsync(CancellationToken cancellationToken = default)
        {
            var expiredCodes = new List<string>();
            var now = DateTime.UtcNow;

            foreach (var code in _fallbackRooms.Keys.ToList())
            {
                var gate = GetLock(code);
                await gate.WaitAsync(cancellationToken);
                try
                {
                    if (_fallbackRooms.TryGetValue(code, out var state) && IsExpired(state, now))
                    {
                        await DeleteRoomAsync(code);
                        expiredCodes.Add(code);
                    }
                }
                finally
                {
                    gate.Release();
                }
            }

            foreach (var key in _failedAttempts.Keys.ToList())
            {
                var roomPrefix = key.Split(':')[0];
                if (!_fallbackRooms.ContainsKey(roomPrefix))
                {
                    _failedAttempts.TryRemove(key, out _);
                }
            }

            return expiredCodes;
        }

        public async Task<SpinRoomSnapshotDto?> GetRoomAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            var state = await LoadRoomAsync(NormalizeCode(roomCode));
            if (state == null || IsExpired(state, DateTime.UtcNow)) return null;
            return ToSnapshot(state, includeHostSecrets: false);
        }

        public async Task<string?> GetHostConnectionIdAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            var state = await LoadRoomAsync(NormalizeCode(roomCode));
            if (state == null || IsExpired(state, DateTime.UtcNow) || !state.HostOnline) return null;
            return state.HostConnectionId;
        }

        private static bool IsHostCaller(RoomState state, string connectionId, Guid? callerUserId) =>
            state.HostConnectionId == connectionId ||
            (callerUserId.HasValue && callerUserId.Value == state.HostUserId);

        private static bool IsExpired(RoomState state, DateTime nowUtc)
        {
            if (nowUtc >= state.ExpiresAtUtc) return true;
            if (nowUtc - state.LastActivityAtUtc >= RoomIdleTimeout) return true;

            if (!state.HostOnline && state.HostDisconnectedAtUtc.HasValue &&
                nowUtc - state.HostDisconnectedAtUtc.Value >= HostDisconnectGrace)
            {
                return true;
            }

            var anyOnline = state.Participants.Values.Any(p => p.IsOnline);
            if (!anyOnline && nowUtc - state.LastActivityAtUtc >= EmptyRoomGrace)
            {
                return true;
            }

            return false;
        }

        private SemaphoreSlim GetLock(string roomCode) =>
            _roomLocks.GetOrAdd(roomCode, _ => new SemaphoreSlim(1, 1));

        private async Task SaveRoomAsync(RoomState state)
        {
            _fallbackRooms[state.RoomCode] = state;

            if (_redis.IsConnected)
            {
                try
                {
                    var db = _redis.GetDatabase();
                    var remaining = state.ExpiresAtUtc - DateTime.UtcNow;
                    if (remaining > TimeSpan.Zero)
                    {
                        await db.StringSetAsync($"spin_room:{state.RoomCode}", JsonSerializer.Serialize(state), remaining);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Redis unavailable when saving spin room {RoomCode}; keeping in-memory copy.", state.RoomCode);
                }
            }
        }

        private async Task DeleteRoomAsync(string roomCode)
        {
            _fallbackRooms.TryRemove(roomCode, out _);
            _roomLocks.TryRemove(roomCode, out _);

            if (_redis.IsConnected)
            {
                try
                {
                    var db = _redis.GetDatabase();
                    await db.KeyDeleteAsync($"spin_room:{roomCode}");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Redis unavailable when deleting spin room {RoomCode}.", roomCode);
                }
            }
        }

        private async Task<RoomState?> LoadRoomAsync(string roomCode)
        {
            if (_fallbackRooms.TryGetValue(roomCode, out var cached))
            {
                return cached;
            }

            if (_redis.IsConnected)
            {
                try
                {
                    var db = _redis.GetDatabase();
                    var raw = await db.StringGetAsync($"spin_room:{roomCode}");
                    if (raw.HasValue)
                    {
                        var deserialized = JsonSerializer.Deserialize<RoomState>(raw.ToString());
                        if (deserialized != null)
                        {
                            _fallbackRooms[roomCode] = deserialized;
                            return deserialized;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Redis unavailable when loading spin room {RoomCode}.", roomCode);
                }
            }

            return null;
        }

        private static SpinRoomSnapshotDto ToSnapshot(RoomState state, bool includeHostSecrets)
        {
            var participants = state.Participants.Values
                .Select(p => new SpinRoomParticipantDto(p.ParticipantId, p.DisplayName, p.IsHost, p.IsOnline))
                .ToList();

            var dishes = state.Dishes
                .Select(d => new SpinRoomDishVoteDto(
                    d.DishId,
                    d.Name,
                    d.CategoryName,
                    d.ProfileImageUrl,
                    d.VotedConnectionIds.Count,
                    d.VotedConnectionIds
                        .Select(cid => state.Participants.TryGetValue(cid, out var p) ? p.DisplayName : "Guest")
                        .ToList()))
                .OrderByDescending(d => d.Votes)
                .ThenBy(d => d.Name)
                .ToList();

            var pending = includeHostSecrets
                ? state.PendingRequests.Select(r => new PendingJoinRequestDto(r.RequestId, r.DisplayName, r.RequestedAtUtc)).ToList()
                : null;

            return new SpinRoomSnapshotDto(
                state.RoomCode,
                state.CollectionId,
                state.CollectionName,
                state.HostName,
                state.HostOnline,
                participants,
                dishes,
                state.Result,
                state.ExpiresAtUtc,
                pending,
                includeHostSecrets ? state.Passcode : null);
        }

        private static string GenerateRoomCode()
        {
            var chars = new char[6];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = RoomAlphabet[RandomNumberGenerator.GetInt32(0, RoomAlphabet.Length)];
            }
            return new string(chars);
        }

        private static string HashPasscode(string passcode) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passcode)));

        private static bool VerifyPasscode(string providedPasscode, string expectedHashHex)
        {
            var providedBytes = SHA256.HashData(Encoding.UTF8.GetBytes(providedPasscode));
            var expectedBytes = Convert.FromHexString(expectedHashHex);
            return CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
        }

        private static string NormalizeCode(string code) =>
            (code ?? string.Empty).Trim().ToUpperInvariant();

        private static string SanitizeName(string? name, string fallback)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return fallback;
            return trimmed.Length > 30 ? trimmed[..30] : trimmed;
        }

        private sealed class RoomState
        {
            public string RoomCode { get; set; } = string.Empty;
            public string Passcode { get; set; } = string.Empty;
            public string PasscodeHash { get; set; } = string.Empty;
            public Guid CollectionId { get; set; }
            public string CollectionName { get; set; } = string.Empty;
            public Guid HostUserId { get; set; }
            public string HostConnectionId { get; set; } = string.Empty;
            public string HostName { get; set; } = string.Empty;
            public bool HostOnline { get; set; } = true;
            public DateTime CreatedAtUtc { get; set; }
            public DateTime LastActivityAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
            public DateTime? HostDisconnectedAtUtc { get; set; }
            public List<RoomDish> Dishes { get; set; } = new();
            public Dictionary<string, RoomParticipant> Participants { get; set; } = new();
            public List<PendingJoinRequest> PendingRequests { get; set; } = new();
            public SpinRoomResultDto? Result { get; set; }
        }

        private sealed class RoomParticipant
        {
            public string ParticipantId { get; set; } = string.Empty;
            public string ConnectionId { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public bool IsHost { get; set; }
            public bool IsOnline { get; set; } = true;
        }

        private sealed class PendingJoinRequest
        {
            public string RequestId { get; set; } = string.Empty;
            public string ConnectionId { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public DateTime RequestedAtUtc { get; set; }
        }

        private sealed class RoomDish
        {
            public Guid DishId { get; set; }
            public string Name { get; set; } = string.Empty;
            public string CategoryName { get; set; } = string.Empty;
            public string? ProfileImageUrl { get; set; }
            public HashSet<string> VotedConnectionIds { get; set; } = new();
        }
    }
}
