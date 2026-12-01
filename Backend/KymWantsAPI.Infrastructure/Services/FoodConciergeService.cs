using FluentValidation;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using MapsterMapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using System.Text.Json;

namespace KymWantsAPI.Infrastructure.Services
{
    public class FoodConciergeService : IFoodConciergeService
    {
        private readonly ICollectionRepository _collectionRepository;
        private readonly ISpinHistoryRepository _spinHistoryRepository;
        private readonly ITokenBudgetService _tokenBudgetService;
        private readonly IMapper _mapper;
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<FoodConciergeService> _logger;
        private readonly IValidator<ConciergeRecommendRequestDto> _recommendValidator;
        private readonly IValidator<GenerateCollectionRequestDto> _generateValidator;

        public FoodConciergeService(
            ICollectionRepository collectionRepository,
            ISpinHistoryRepository spinHistoryRepository,
            ITokenBudgetService tokenBudgetService,
            IMapper mapper,
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<FoodConciergeService> logger,
            IValidator<ConciergeRecommendRequestDto> recommendValidator,
            IValidator<GenerateCollectionRequestDto> generateValidator)
        {
            _collectionRepository = collectionRepository;
            _spinHistoryRepository = spinHistoryRepository;
            _tokenBudgetService = tokenBudgetService;
            _mapper = mapper;
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
            _recommendValidator = recommendValidator;
            _generateValidator = generateValidator;
        }

        public async Task<ConciergeRecommendResponseDto> RecommendFromUserDishesAsync(
            Guid userId,
            string prompt,
            string clientKey,
            CancellationToken cancellationToken = default)
        {
            await _recommendValidator.ValidateAndThrowAsync(new ConciergeRecommendRequestDto(prompt), cancellationToken);
            await EnsureWithinBudgetAsync(clientKey, cancellationToken);

            var collections = await _collectionRepository.GetAllByUserAsync(userId, cancellationToken);
            var dishDtos = collections
                .SelectMany(c => c.CollectionDishes.Select(cd => cd.Dish))
                .Where(d => d != null)
                .GroupBy(d => d.Id)
                .Select(g => _mapper.Map<DishResponseDto>(g.First()))
                .ToList();

            if (dishDtos.Count == 0)
            {
                return new ConciergeRecommendResponseDto(
                    "You don't have any saved dishes yet! Try generating a new collection with AI or adding dishes to one of your collections first.",
                    new List<Guid>(),
                    new List<DishResponseDto>(),
                    0);
            }

            var recentHistory = await _spinHistoryRepository.GetRecentByUserAsync(userId, 10, cancellationToken);

            var dishCatalog = dishDtos.Select(d => new
            {
                id = d.Id,
                name = d.Name,
                category = d.CategoryName,
                description = d.Description,
                priceTier = d.PriceTier,
                prepMinutes = d.PrepMinutes,
                tags = d.Tags ?? new List<string>()
            });

            var recentMeals = recentHistory.Select(h => new
            {
                dishName = h.DishName,
                eatenDaysAgo = Math.Max(0, (int)(DateTime.UtcNow - h.AcceptedAtUtc).TotalDays)
            });

            var systemPrompt =
                "You are KymWants Food Concierge. Recommend 1 to 6 dishes strictly from the user's saved dish catalog matching their mood, constraints, and avoiding very recent meals when possible. " +
                "Respond ONLY with valid JSON matching: {\"answer\":\"friendly concise explanation\",\"recommendedDishIds\":[\"guid\"]}.\n\n" +
                $"USER DISH CATALOG:\n{JsonSerializer.Serialize(dishCatalog)}\n\n" +
                $"RECENT MEALS:\n{JsonSerializer.Serialize(recentMeals)}";

            var (rawContent, totalTokens) = await CallOpenRouterAsync(systemPrompt, prompt, clientKey, cancellationToken);

            var validById = dishDtos.ToDictionary(d => d.Id);
            var parsedIds = new List<Guid>();
            string answer = rawContent;

            try
            {
                var cleaned = StripMarkdownFences(rawContent);
                using var json = JsonDocument.Parse(cleaned);
                if (json.RootElement.TryGetProperty("answer", out var ansProp) && ansProp.ValueKind == JsonValueKind.String)
                {
                    answer = ansProp.GetString() ?? answer;
                }
                if (json.RootElement.TryGetProperty("recommendedDishIds", out var idsProp) && idsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in idsProp.EnumerateArray())
                    {
                        if (el.ValueKind == JsonValueKind.String &&
                            Guid.TryParse(el.GetString(), out var id) &&
                            validById.ContainsKey(id) &&
                            !parsedIds.Contains(id))
                        {
                            parsedIds.Add(id);
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Concierge recommendation returned non-JSON content; falling back to plain answer text.");
            }

            var recommendedDishes = parsedIds.Select(id => validById[id]).ToList();
            return new ConciergeRecommendResponseDto(answer, parsedIds, recommendedDishes, totalTokens);
        }

        public async Task<GenerateCollectionResponseDto> GenerateCollectionAsync(
            Guid userId,
            string prompt,
            int dishCount,
            string clientKey,
            CancellationToken cancellationToken = default)
        {
            await _generateValidator.ValidateAndThrowAsync(new GenerateCollectionRequestDto(prompt, dishCount), cancellationToken);
            await EnsureWithinBudgetAsync(clientKey, cancellationToken);

            var systemPrompt =
                $"You are KymWants Menu Architect. Generate a themed food collection with exactly {dishCount} dishes based on the user's request. " +
                "Categories MUST use these integer IDs: 1=Main Course, 2=Appetizer, 3=Dessert, 4=Beverage, 5=Snack, 6=Side Dish. " +
                "priceTier is 1 ($), 2 ($$), or 3 ($$$). prepMinutes is an integer estimate (5-120). tags is 1-4 short lowercase tags. " +
                "Respond ONLY with valid JSON matching: " +
                "{\"collectionName\":\"...\",\"dishes\":[{\"name\":\"...\",\"categoryId\":1,\"description\":\"...\",\"priceTier\":2,\"prepMinutes\":20,\"tags\":[\"warm\",\"savory\"]}]}.";

            var (rawContent, totalTokens) = await CallOpenRouterAsync(systemPrompt, prompt, clientKey, cancellationToken);
            var cleaned = StripMarkdownFences(rawContent);

            using var json = JsonDocument.Parse(cleaned);
            var root = json.RootElement;

            var collectionName = root.TryGetProperty("collectionName", out var nameProp) && nameProp.ValueKind == JsonValueKind.String
                ? (nameProp.GetString() ?? "AI Curated Menu").Trim()
                : "AI Curated Menu";
            if (collectionName.Length > 100) collectionName = collectionName[..100];

            var dishes = new List<GeneratedDishPreviewDto>();
            if (root.TryGetProperty("dishes", out var dishesProp) && dishesProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dishesProp.EnumerateArray().Take(15))
                {
                    var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                        ? n.GetString()?.Trim()
                        : null;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Length > 150) name = name[..150];

                    var categoryId = item.TryGetProperty("categoryId", out var c) && c.TryGetInt32(out var cid) && cid is >= 1 and <= 6
                        ? cid
                        : 1;

                    var description = item.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String
                        ? d.GetString()?.Trim()
                        : null;
                    if (description?.Length > 1000) description = description[..1000];

                    short? priceTier = item.TryGetProperty("priceTier", out var pt) && pt.TryGetInt16(out var ptv) && ptv is >= 1 and <= 3
                        ? ptv
                        : null;

                    int? prepMinutes = item.TryGetProperty("prepMinutes", out var pm) && pm.TryGetInt32(out var pmv) && pmv is >= 1 and <= 480
                        ? pmv
                        : null;

                    var tags = new List<string>();
                    if (item.TryGetProperty("tags", out var tg) && tg.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in tg.EnumerateArray().Take(5))
                        {
                            var val = t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
                            if (!string.IsNullOrWhiteSpace(val) && val.Length <= 30 && !tags.Contains(val, StringComparer.OrdinalIgnoreCase))
                            {
                                tags.Add(val);
                            }
                        }
                    }

                    dishes.Add(new GeneratedDishPreviewDto(name, categoryId, description, priceTier, prepMinutes, tags));
                }
            }

            if (dishes.Count == 0)
            {
                throw new InvalidOperationException("AI did not produce any valid dishes for this prompt.");
            }

            return new GenerateCollectionResponseDto(collectionName, dishes, totalTokens);
        }

        private async Task EnsureWithinBudgetAsync(string clientKey, CancellationToken cancellationToken)
        {
            if (await _tokenBudgetService.IsRateLimitedAsync(clientKey, cancellationToken: cancellationToken))
            {
                throw new RateLimitExceededException("Rate limit reached. Please wait a minute before asking another question.");
            }

            if (!await _tokenBudgetService.HasAvailableTokenBudgetAsync(clientKey, cancellationToken: cancellationToken))
            {
                throw new RateLimitExceededException("Daily AI query limit reached for your session.");
            }
        }

        private async Task<(string Content, int TokensUsed)> CallOpenRouterAsync(
            string systemPrompt,
            string userPrompt,
            string clientKey,
            CancellationToken cancellationToken)
        {
            var chatModel = _configuration["OpenRouter:ChatModel"] ?? "openrouter/free";
            var payload = new
            {
                model = chatModel,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                }
            };

            var response = await _httpClient.PostAsJsonAsync("https://openrouter.ai/api/v1/chat/completions", payload, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("OpenRouter HTTP {StatusCode}: {Body}", response.StatusCode, responseBody);
                throw new HttpRequestException($"OpenRouter HTTP {response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;

            if (root.TryGetProperty("error", out var errorElement))
            {
                var errorMsg = errorElement.TryGetProperty("message", out var msg) ? msg.GetString() : responseBody;
                throw new InvalidOperationException($"OpenRouter Error: {errorMsg}");
            }

            if (!root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array ||
                choices.GetArrayLength() == 0)
            {
                throw new InvalidOperationException("OpenRouter response did not contain 'choices'.");
            }

            var content = choices[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            var totalTokens = root.TryGetProperty("usage", out var usage) && usage.TryGetProperty("total_tokens", out var tokens)
                ? tokens.GetInt32()
                : 0;

            if (totalTokens > 0)
            {
                await _tokenBudgetService.RecordTokenUsageAsync(clientKey, totalTokens, cancellationToken);
            }

            return (content, totalTokens);
        }

        private static string StripMarkdownFences(string raw)
        {
            var trimmed = raw.Trim();
            if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                return trimmed;
            }

            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }

            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
            {
                trimmed = trimmed[..lastFence];
            }

            return trimmed.Trim();
        }
    }
}
