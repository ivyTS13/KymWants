using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace KymWantsAPI.Presentation.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class ChatController : ControllerBase
    {
        private readonly IRagChatService _ragChatService;
        private readonly IFoodConciergeService _foodConciergeService;
        private readonly IValidator<ChatRequestDto> _validator;

        public ChatController(
            IRagChatService ragChatService,
            IFoodConciergeService foodConciergeService,
            IValidator<ChatRequestDto> validator)
        {
            _ragChatService = ragChatService;
            _foodConciergeService = foodConciergeService;
            _validator = validator;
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

        private string ResolveClientKey()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                           ?? User.FindFirst("sub")?.Value;
            if (!string.IsNullOrWhiteSpace(userIdClaim))
            {
                return $"user:{userIdClaim}";
            }

            return Request.Headers["X-Client-IP"].FirstOrDefault()?.Trim()
                ?? HttpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown_client";
        }

        [HttpPost("ask")]
        public async Task<IActionResult> Ask([FromBody] ChatRequestDto request, CancellationToken cancellationToken)
        {
            await _validator.ValidateAndThrowAsync(request, cancellationToken);

            var response = await _ragChatService.AskAsync(request.Question, ResolveClientKey(), cancellationToken);
            return Ok(response);
        }

        [HttpPost("recommend")]
        public async Task<ActionResult<ConciergeRecommendResponseDto>> Recommend(
            [FromBody] ConciergeRecommendRequestDto request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            var response = await _foodConciergeService.RecommendFromUserDishesAsync(
                userId,
                request.Prompt,
                ResolveClientKey(),
                cancellationToken);
            return Ok(response);
        }

        [HttpPost("generate-collection")]
        public async Task<ActionResult<GenerateCollectionResponseDto>> GenerateCollection(
            [FromBody] GenerateCollectionRequestDto request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            var response = await _foodConciergeService.GenerateCollectionAsync(
                userId,
                request.Prompt,
                request.DishCount,
                ResolveClientKey(),
                cancellationToken);
            return Ok(response);
        }
    }
}
