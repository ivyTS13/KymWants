using System.Net.Http.Headers;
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
    public class GroqTextClient : IGroqLlmProvider
    {
        private const string ProviderName = "groq";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly HttpClient _httpClient;
        private readonly GroqOptions _options;
        private readonly ILogger<GroqTextClient> _logger;

        public GroqTextClient(
            HttpClient httpClient,
            IOptions<GroqOptions> options,
            ILogger<GroqTextClient> logger)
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
                throw new InvalidOperationException("Configuration error: 'Groq:ApiKey' is missing.");
            }

            var modelId = string.IsNullOrWhiteSpace(_options.ChatModel)
                ? "openai/gpt-oss-20b"
                : _options.ChatModel.Trim();

            var requestUri = BuildChatCompletionsUri();
            var payload = BuildPayload(modelId, systemInstruction, userPrompt, expectJson, stream: false);

            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: SerializerOptions)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey.Trim());

            _logger.LogInformation(
                "Sending chat completion request to Groq model '{Model}' (tier={ServiceTier}, expectJson={ExpectJson}).",
                modelId,
                _options.ServiceTier,
                expectJson);

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Groq API HTTP {StatusCode} Error: {ResponseBody}",
                    response.StatusCode,
                    responseBody);
                throw new HttpRequestException(
                    $"Groq API HTTP {(int)response.StatusCode} ({response.StatusCode}): {responseBody}",
                    null,
                    response.StatusCode);
            }

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;

            EnsureNoInlineError(root, responseBody);

            if (!root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array ||
                choices.GetArrayLength() == 0)
            {
                _logger.LogError("Groq response missing 'choices'. Body: {ResponseBody}", responseBody);
                throw new InvalidOperationException("Groq response did not contain 'choices'.");
            }

            var content = choices[0].TryGetProperty("message", out var message) &&
                          message.TryGetProperty("content", out var contentProp) &&
                          contentProp.ValueKind == JsonValueKind.String
                ? contentProp.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(content))
            {
                _logger.LogError("Groq response contained empty message content. Body: {ResponseBody}", responseBody);
                throw new InvalidOperationException("Groq response did not contain message content.");
            }

            var totalTokens = ExtractTotalTokens(root) ?? 0;
            return new LlmGenerationResult(content, totalTokens, ProviderName);
        }

        public async IAsyncEnumerable<LlmStreamEvent> StreamGenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!IsConfigured)
            {
                throw new InvalidOperationException("Configuration error: 'Groq:ApiKey' is missing.");
            }

            var modelId = string.IsNullOrWhiteSpace(_options.ChatModel)
                ? "openai/gpt-oss-20b"
                : _options.ChatModel.Trim();

            var requestUri = BuildChatCompletionsUri();
            var payload = BuildPayload(modelId, systemInstruction, userPrompt, expectJson, stream: true);

            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: SerializerOptions)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey.Trim());

            _logger.LogInformation(
                "Sending streaming chat completion request to Groq model '{Model}' (tier={ServiceTier}, expectJson={ExpectJson}).",
                modelId,
                _options.ServiceTier,
                expectJson);

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError(
                    "Groq streaming API HTTP {StatusCode} Error: {ResponseBody}",
                    response.StatusCode,
                    errorBody);
                throw new HttpRequestException(
                    $"Groq API HTTP {(int)response.StatusCode} ({response.StatusCode}): {errorBody}",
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
                if (string.IsNullOrEmpty(data))
                {
                    continue;
                }

                if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
                {
                    break;
                }

                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;

                EnsureNoInlineError(root, data);

                var usageTokens = ExtractTotalTokens(root);
                if (usageTokens.HasValue)
                {
                    lastTotalTokens = usageTokens.Value;
                }

                if (root.TryGetProperty("choices", out var choices) &&
                    choices.ValueKind == JsonValueKind.Array &&
                    choices.GetArrayLength() > 0)
                {
                    var firstChoice = choices[0];
                    if (firstChoice.TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("content", out var deltaContentProp) &&
                        deltaContentProp.ValueKind == JsonValueKind.String)
                    {
                        var deltaText = deltaContentProp.GetString();
                        if (!string.IsNullOrEmpty(deltaText))
                        {
                            emittedAnyText = true;
                            yield return new LlmStreamEvent(deltaText, null, ProviderName);
                        }
                    }
                }
            }

            if (!emittedAnyText)
            {
                throw new InvalidOperationException("Groq stream did not produce any text content.");
            }

            yield return new LlmStreamEvent(null, lastTotalTokens, ProviderName, IsCompleted: true);
        }

        private Uri BuildChatCompletionsUri()
        {
            const string relativePath = "chat/completions";
            return _httpClient.BaseAddress != null
                ? new Uri(relativePath, UriKind.Relative)
                : new Uri(GroqOptions.NormalizeBaseUri(_options.BaseUrl), relativePath);
        }

        private object BuildPayload(
            string modelId,
            string systemInstruction,
            string userPrompt,
            bool expectJson,
            bool stream)
        {
            var messages = new List<object>(2);
            if (!string.IsNullOrWhiteSpace(systemInstruction))
            {
                messages.Add(new { role = "system", content = systemInstruction });
            }
            messages.Add(new { role = "user", content = userPrompt });

            var serviceTier = string.IsNullOrWhiteSpace(_options.ServiceTier)
                ? null
                : _options.ServiceTier.Trim();

            return new
            {
                model = modelId,
                service_tier = serviceTier,
                messages,
                response_format = expectJson ? new { type = "json_object" } : null,
                stream = stream ? true : (bool?)null,
                stream_options = stream ? new { include_usage = true } : null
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
            _logger.LogError("Groq API returned inline error: {ErrorMessage}", errorMsg);
            throw new InvalidOperationException($"Groq API Error: {errorMsg}");
        }

        private static int? ExtractTotalTokens(JsonElement root)
        {
            if (TryReadUsageObject(root, out var rootTokens))
            {
                return rootTokens;
            }

            if (root.TryGetProperty("x_groq", out var xGroq) &&
                TryReadUsageObject(xGroq, out var xGroqTokens))
            {
                return xGroqTokens;
            }

            return null;
        }

        private static bool TryReadUsageObject(JsonElement container, out int totalTokens)
        {
            totalTokens = 0;
            if (!container.TryGetProperty("usage", out var usage) ||
                usage.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (usage.TryGetProperty("total_tokens", out var totalProp) &&
                totalProp.TryGetInt32(out var totalVal))
            {
                totalTokens = totalVal;
                return true;
            }

            var promptTokens = usage.TryGetProperty("prompt_tokens", out var promptProp) &&
                promptProp.TryGetInt32(out var pVal)
                ? pVal
                : 0;
            var completionTokens = usage.TryGetProperty("completion_tokens", out var compProp) &&
                compProp.TryGetInt32(out var cVal)
                ? cVal
                : 0;

            if (promptTokens > 0 || completionTokens > 0)
            {
                totalTokens = promptTokens + completionTokens;
                return true;
            }

            return false;
        }
    }
}
