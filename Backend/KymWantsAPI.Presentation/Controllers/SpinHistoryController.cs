using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace KymWantsAPI.Presentation.Controllers
{
    [EnableRateLimiting("StandardLimit")]
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class SpinHistoryController : ControllerBase
    {
        private readonly ISpinHistoryService _spinHistoryService;

        public SpinHistoryController(ISpinHistoryService spinHistoryService)
        {
            _spinHistoryService = spinHistoryService;
        }

        private Guid GetCurrentUserId()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                           ?? User.FindFirst("sub")?.Value;

            if (Guid.TryParse(userIdClaim, out var userId))
            {
                return userId;
            }

            throw new UnauthorizedAccessException("User ID claim missing or invalid.");
        }

        [HttpGet("me")]
        public async Task<ActionResult<List<SpinHistoryItemDto>>> GetMyHistory([FromQuery] int limit = 20, CancellationToken cancellationToken = default)
        {
            var userId = GetCurrentUserId();
            var history = await _spinHistoryService.GetMyHistoryAsync(userId, limit, cancellationToken);
            return Ok(history);
        }

        [HttpPost]
        public async Task<ActionResult<SpinHistoryItemDto>> Record([FromBody] RecordSpinHistoryDto dto, CancellationToken cancellationToken = default)
        {
            var userId = GetCurrentUserId();
            var created = await _spinHistoryService.RecordAsync(dto, userId, cancellationToken);
            return Ok(created);
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
        {
            var userId = GetCurrentUserId();
            await _spinHistoryService.DeleteAsync(id, userId, cancellationToken);
            return NoContent();
        }
    }
}
