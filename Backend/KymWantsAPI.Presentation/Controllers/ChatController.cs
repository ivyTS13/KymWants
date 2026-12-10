using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KymWantsAPI.Presentation.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class ChatController : ControllerBase
    {
        private static readonly JsonSerializerOptions SseJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IRagChatService _ragChatService;
        private readonly IFoodConciergeService _foodConciergeService;
        private readonly IValidator<ChatRequestDto> _validator;
        private readonly ILogger<ChatController> _logger;

        public ChatController(
            IRagChatService ragChatService,
            IFoodConciergeService foodConciergeService,
            IValidator<ChatRequestDto> validator,
            ILogger<ChatController> logger)
        {
            _ragChatService = ragChatService;
            _foodConciergeService = foodConciergeService;
            _validator = validator;
            _logger = logger;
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

        [HttpPost("ask/stream")]
        public async Task AskStream([FromBody] ChatRequestDto request, CancellationToken cancellationToken)
        {
            await _validator.ValidateAndThrowAsync(request, cancellationToken);

            await using var enumerator = _ragChatService
                .AskStreamAsync(request.Question, ResolveClientKey(), cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            // Advance once BEFORE setting SSE headers so 400/429 exceptions flow through GlobalExceptionHandler cleanly.
            var hasMore = await enumerator.MoveNextAsync();

            HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            Response.ContentType = "text/event-stream; charset=utf-8";
            Response.Headers.CacheControl = "no-cache, no-store";
            Response.Headers["X-Accel-Buffering"] = "no";

            if (!hasMore)
            {
                return;
            }

            await WriteSseChunkAsync(enumerator.Current, cancellationToken);

            try
            {
                while (await enumerator.MoveNextAsync())
                {
                    await WriteSseChunkAsync(enumerator.Current, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Client closed stream; exit cleanly.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while streaming RAG chat SSE response.");
                await WriteSseEventAsync(
                    "error",
                    new ChatStreamChunkDto("error", Message: "The assistant was interrupted. Please try again."),
                    CancellationToken.None);
            }
        }

        private async Task WriteSseChunkAsync(ChatStreamChunkDto chunk, CancellationToken cancellationToken)
        {
            await WriteSseEventAsync(chunk.Type, chunk, cancellationToken);
        }

        private async Task WriteSseEventAsync(string eventName, object payload, CancellationToken cancellationToken)
        {
            var json = JsonSerializer.Serialize(payload, SseJsonOptions);
            var frame = $"event: {eventName}\ndata: {json}\n\n";
            var bytes = Encoding.UTF8.GetBytes(frame);
            await Response.Body.WriteAsync(bytes, cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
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
