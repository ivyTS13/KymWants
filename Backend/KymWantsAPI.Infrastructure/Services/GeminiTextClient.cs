using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using KymWantsAPI.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KymWantsAPI.Infrastructure.Services
{
    public class GeminiTextClient : IGeminiLlmProvider
    {
        private const string ProviderName = "gemini";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly HttpClient _httpClient;
        private readonly GeminiOptions _options;
        private readonly ILogger<GeminiTextClient> _logger;

        public GeminiTextClient(
            HttpClient httpClient,
            IOptions<GeminiOptions> options,
            ILogger<GeminiTextClient> logger)
        {
            _httpClient = httpClient;
            _options = options.Value;
            _logger = logger;
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

        public async Task<LlmGenerationResult> GenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
            {
                throw new InvalidOperationException("Configuration error: 'Gemini:ApiKey' is missing.");
            }

            var modelId = GeminiOptions.NormalizeModelId(_options.ChatModel, "gemini-3.5-flash-lite");
            var requestUri = BuildRequestUri($"models/{Uri.EscapeDataString(modelId)}:generateContent");
            var payload = BuildPayload(systemInstruction, userPrompt, expectJson);

            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: SerializerOptions)
            };
            request.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey.Trim());

            _logger.LogInformation(
                "Sending generateContent request to Gemini model '{Model}' (expectJson={ExpectJson}).",
                modelId,
                expectJson);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Gemini generateContent HTTP {StatusCode} Error: {ResponseBody}",
                    response.StatusCode,
                    responseBody);
                throw new HttpRequestException(
                    $"Gemini API HTTP {(int)response.StatusCode} ({response.StatusCode}): {responseBody}",
                    null,
                    response.StatusCode);
            }

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;

            EnsureNoInlineError(root, responseBody);
            var text = ExtractNonThoughtText(root, responseBody, throwIfEmptyCandidates: true);

            if (string.IsNullOrWhiteSpace(text))
            {
                _logger.LogError("Gemini candidate contained no non-thought text content. Body: {ResponseBody}", responseBody);
                throw new InvalidOperationException("Gemini response did not contain text content.");
            }

            var totalTokens = ExtractUsageTokens(root) ?? 0;
            return new LlmGenerationResult(text, totalTokens, ProviderName);
        }

        public async IAsyncEnumerable<LlmStreamEvent> StreamGenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
            {
                throw new InvalidOperationException("Configuration error: 'Gemini:ApiKey' is missing.");
            }

            var modelId = GeminiOptions.NormalizeModelId(_options.ChatModel, "gemini-3.5-flash-lite");
            var requestUri = BuildRequestUri($"models/{Uri.EscapeDataString(modelId)}:streamGenerateContent?alt=sse");
            var payload = BuildPayload(systemInstruction, userPrompt, expectJson);

            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: SerializerOptions)
            };
            request.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey.Trim());

            _logger.LogInformation(
                "Sending streamGenerateContent SSE request to Gemini model '{Model}' (expectJson={ExpectJson}).",
                modelId,
                expectJson);

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError(
                    "Gemini streamGenerateContent HTTP {StatusCode} Error: {ResponseBody}",
                    response.StatusCode,
                    errorBody);
                throw new HttpRequestException(
                    $"Gemini API HTTP {(int)response.StatusCode} ({response.StatusCode}): {errorBody}",
                    null,
                    response.StatusCode);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var emittedAnyText = false;
            var lastTotalTokens = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var line = await reader.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var data = line["data:".Length..].Trim();
                if (string.IsNullOrEmpty(data) || string.Equals(data, "[DONE]", StringComparison.Ordinal))
                {
                    continue;
                }

                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;

                EnsureNoInlineError(root, data);

                var usageTokens = ExtractUsageTokens(root);
                if (usageTokens.HasValue)
                {
                    lastTotalTokens = usageTokens.Value;
                }

                var deltaText = ExtractNonThoughtText(root, data, throwIfEmptyCandidates: false);
                if (!string.IsNullOrEmpty(deltaText))
                {
                    emittedAnyText = true;
                    yield return new LlmStreamEvent(deltaText, null, ProviderName);
                }
            }

            if (!emittedAnyText)
            {
                throw new InvalidOperationException("Gemini stream did not produce any text content.");
            }

            yield return new LlmStreamEvent(null, lastTotalTokens, ProviderName, IsCompleted: true);
        }

        private Uri BuildRequestUri(string relativePath)
        {
            return _httpClient.BaseAddress != null
                ? new Uri(relativePath, UriKind.Relative)
                : new Uri(GeminiOptions.NormalizeBaseUri(_options.BaseUrl), relativePath);
        }

        private static object BuildPayload(string systemInstruction, string userPrompt, bool expectJson)
        {
            return new
            {
                systemInstruction = string.IsNullOrWhiteSpace(systemInstruction)
                    ? null
                    : new { parts = new[] { new { text = systemInstruction } } },
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = userPrompt } }
                    }
                },
                generationConfig = expectJson
                    ? new { responseMimeType = "application/json" }
                    : null
            };
        }

        private void EnsureNoInlineError(JsonElement root, string rawBody)
        {
            if (!root.TryGetProperty("error", out var errorElement))
            {
                return;
            }

            var errorMsg = errorElement.TryGetProperty("message", out var msg)
                ? msg.GetString()
                : rawBody;
            _logger.LogError("Gemini API returned inline error: {ErrorMessage}", errorMsg);
            throw new InvalidOperationException($"Gemini API Error: {errorMsg}");
        }

        private string ExtractNonThoughtText(JsonElement root, string rawBody, bool throwIfEmptyCandidates)
        {
            if (!root.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                string? blockReason = null;
                if (root.TryGetProperty("promptFeedback", out var promptFeedback) &&
                    promptFeedback.TryGetProperty("blockReason", out var reasonProp) &&
                    reasonProp.ValueKind == JsonValueKind.String)
                {
                    blockReason = reasonProp.GetString();
                }

                if (!string.IsNullOrWhiteSpace(blockReason))
                {
                    _logger.LogError("Gemini blocked prompt. BlockReason: {BlockReason}. Body: {Body}", blockReason, rawBody);
                    throw new InvalidOperationException($"Gemini blocked the prompt ({blockReason}).");
                }

                if (throwIfEmptyCandidates)
                {
                    _logger.LogError("Gemini response missing 'candidates'. Body: {ResponseBody}", rawBody);
                    throw new InvalidOperationException("Gemini response did not contain 'candidates'.");
                }

                return string.Empty;
            }

            var textBuilder = new StringBuilder();
            var firstCandidate = candidates[0];
            if (firstCandidate.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var thoughtProp) &&
                        thoughtProp.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

                    if (part.TryGetProperty("text", out var textProp) &&
                        textProp.ValueKind == JsonValueKind.String)
                    {
                        textBuilder.Append(textProp.GetString());
                    }
                }
            }

            return textBuilder.ToString();
        }

        private static int? ExtractUsageTokens(JsonElement root)
        {
            if (!root.TryGetProperty("usageMetadata", out var usageMetadata))
            {
                return null;
            }

            if (usageMetadata.TryGetProperty("totalTokenCount", out var totalProp) &&
                totalProp.TryGetInt32(out var totalVal))
            {
                return totalVal;
            }

            var promptTokens = usageMetadata.TryGetProperty("promptTokenCount", out var promptProp) &&
                promptProp.TryGetInt32(out var pVal)
                ? pVal
                : 0;
            var candidateTokens = usageMetadata.TryGetProperty("candidatesTokenCount", out var candProp) &&
                candProp.TryGetInt32(out var cVal)
                ? cVal
                : 0;

            return promptTokens + candidateTokens;
        }
    }
}
