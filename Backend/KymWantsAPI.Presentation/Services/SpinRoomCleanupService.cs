using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Presentation.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace KymWantsAPI.Presentation.Services
{
    /// <summary>
    /// Periodically sweeps idle, host-abandoned, or expired spin rooms using PeriodicTimer
    /// and notifies connected clients before removing server state.
    /// </summary>
    public class SpinRoomCleanupService : BackgroundService
    {
        private readonly ISpinRoomStore _roomStore;
        private readonly IHubContext<SpinRoomHub> _hubContext;
        private readonly ILogger<SpinRoomCleanupService> _logger;

        public SpinRoomCleanupService(
            ISpinRoomStore roomStore,
            IHubContext<SpinRoomHub> hubContext,
            ILogger<SpinRoomCleanupService> logger)
        {
            _roomStore = roomStore;
            _hubContext = hubContext;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var expiredCodes = await _roomStore.CleanupExpiredRoomsAsync(stoppingToken);
                    foreach (var code in expiredCodes)
                    {
                        await _hubContext.Clients.Group(code)
                            .SendAsync("RoomClosed", "This spin room expired due to inactivity.", stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error during spin room cleanup sweep.");
                }
            }
        }
    }
}
