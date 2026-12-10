using System.Net.Http.Json;
using System.Text.Json;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KymWantsAPI.Infrastructure.Services
{
    public class EmbeddingService : IEmbeddingService
    {
        private readonly HttpClient _httpClient;
        private readonly GeminiOptions _options;
        private readonly ILogger<EmbeddingService> _logger;

        public EmbeddingService(
            HttpClient httpClient,
            IOptions<GeminiOptions> options,
            ILogger<EmbeddingService> logger)
        {
            _httpClient = httpClient;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<float[]> GetEmbeddingAsync(
            string text,
            EmbeddingTaskType taskType = EmbeddingTaskType.RetrievalQuery,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                _logger.LogWarning("GetEmbeddingAsync was called with empty or null text.");
                return Array.Empty<float>();
            }

            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                throw new InvalidOperationException("Configuration error: 'Gemini:ApiKey' is missing.");
            }

            var modelId = GeminiOptions.NormalizeModelId(_options.EmbeddingModel, "gemini-embedding-001");
            var targetDimension = _options.EmbeddingDimension > 0 ? _options.EmbeddingDimension : 1024;
            var geminiTaskType = taskType switch
            {
                EmbeddingTaskType.RetrievalDocument => "RETRIEVAL_DOCUMENT",
                EmbeddingTaskType.RetrievalQuery => "RETRIEVAL_QUERY",
                _ => "RETRIEVAL_QUERY"
            };

            var relativePath = $"models/{Uri.EscapeDataString(modelId)}:embedContent";
            var requestUri = _httpClient.BaseAddress != null
                ? new Uri(relativePath, UriKind.Relative)
                : new Uri(GeminiOptions.NormalizeBaseUri(_options.BaseUrl), relativePath);

            var payload = new
            {
                model = $"models/{modelId}",
                content = new
                {
                    parts = new[] { new { text } }
                },
                taskType = geminiTaskType,
                outputDimensionality = targetDimension
            };

            try
            {
                _logger.LogInformation(
                    "Requesting embedding from Gemini using model '{Model}' (taskType={TaskType}, outputDimensionality={Dimension}). Text length: {Length} chars.",
                    modelId,
                    geminiTaskType,
                    targetDimension,
                    text.Length);

                using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
                {
                    Content = JsonContent.Create(payload)
                };
                request.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey.Trim());

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "Gemini embedding API returned HTTP {StatusCode}: {ErrorBody}",
                        response.StatusCode,
                        responseBody);
                    throw new HttpRequestException(
                        $"Gemini embedding HTTP {(int)response.StatusCode} ({response.StatusCode}): {responseBody}",
                        null,
                        response.StatusCode);
                }

                using var doc = JsonDocument.Parse(responseBody);
                var root = doc.RootElement;

                if (root.TryGetProperty("error", out var errorElement))
                {
                    var errorMsg = errorElement.TryGetProperty("message", out var msg)
                        ? msg.GetString()
                        : responseBody;
                    _logger.LogError("Gemini embedding API returned inline error: {ErrorMessage}", errorMsg);
                    throw new InvalidOperationException($"Gemini embedding Error: {errorMsg}");
                }

                var vectorArray = root
                    .GetProperty("embedding")
                    .GetProperty("values")
                    .EnumerateArray()
                    .Select(x => x.GetSingle())
                    .ToArray();

                if (vectorArray.Length != targetDimension)
                {
                    _logger.LogError(
                        "Gemini returned {ActualDimension} embedding dimensions, expected {ExpectedDimension} for model '{Model}'.",
                        vectorArray.Length,
                        targetDimension,
                        modelId);
                    throw new InvalidOperationException(
                        $"Gemini returned {vectorArray.Length} embedding dimensions, expected {targetDimension}.");
                }

                // Truncated gemini-embedding-001 vectors are not pre-normalized; normalize to unit length for cosine distance search.
                NormalizeInPlace(vectorArray);

                _logger.LogInformation(
                    "Successfully retrieved and normalized Gemini embedding vector with {Dimension} dimensions.",
                    vectorArray.Length);

                return vectorArray;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(
                    ex,
                    "HTTP request failed while fetching embedding from Gemini. Model: {Model}, StatusCode: {StatusCode}",
                    modelId,
                    ex.StatusCode);
                throw;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to parse JSON response from Gemini embedding API. Model: {Model}", modelId);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An unexpected error occurred while generating Gemini embedding. Model: {Model}", modelId);
                throw;
            }
        }

        private static void NormalizeInPlace(float[] vector)
        {
            double sumSquares = 0;
            for (var i = 0; i < vector.Length; i++)
            {
                var value = vector[i];
                sumSquares += (double)value * value;
            }

            var norm = Math.Sqrt(sumSquares);
            if (norm <= 0)
            {
                return;
            }

            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)(vector[i] / norm);
            }
        }
    }
}
