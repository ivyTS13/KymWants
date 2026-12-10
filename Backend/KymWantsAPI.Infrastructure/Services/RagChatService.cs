using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Text;

namespace KymWantsAPI.Infrastructure.Services
{
    public class RagChatService : IRagChatService
    {
        private readonly IEmbeddingService _embeddingService;
        private readonly IDocumentRepository _documentRepository;
        private readonly ITokenBudgetService _tokenBudgetService;
        private readonly ILlmTextClient _llmClient;
        private readonly ILogger<RagChatService> _logger;

        public RagChatService(
            IEmbeddingService embeddingService,
            IDocumentRepository documentRepository,
            ITokenBudgetService tokenBudgetService,
            ILlmTextClient llmClient,
            ILogger<RagChatService> logger)
        {
            _embeddingService = embeddingService;
            _documentRepository = documentRepository;
            _tokenBudgetService = tokenBudgetService;
            _llmClient = llmClient;
            _logger = logger;
        }

        public async Task<ChatResponseDto> AskAsync(string question, string clientKey, CancellationToken cancellationToken = default)
        {
            var (systemInstruction, sources) = await PrepareRagContextAsync(question, clientKey, cancellationToken);

            try
            {
                _logger.LogInformation("Sending RAG chat request for client '{ClientKey}'", clientKey);

                var generation = await _llmClient.GenerateAsync(
                    systemInstruction,
                    question,
                    expectJson: false,
                    cancellationToken);

                if (generation.TotalTokens > 0)
                {
                    await _tokenBudgetService.RecordTokenUsageAsync(clientKey, generation.TotalTokens, cancellationToken);
                }

                return new ChatResponseDto
                {
                    Answer = string.IsNullOrWhiteSpace(generation.Text) ? "No answer generated." : generation.Text,
                    Sources = sources,
                    TokensUsed = generation.TotalTokens
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get RAG chat response from LLM client.");
                throw;
            }
        }

        public async IAsyncEnumerable<ChatStreamChunkDto> AskStreamAsync(
            string question,
            string clientKey,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var (systemInstruction, sources) = await PrepareRagContextAsync(question, clientKey, cancellationToken);

            yield return new ChatStreamChunkDto("meta", Sources: sources);

            var totalTokens = 0;
            string? provider = null;

            await foreach (var evt in _llmClient.StreamGenerateAsync(
                systemInstruction,
                question,
                expectJson: false,
                cancellationToken))
            {
                provider = evt.Provider;

                if (!string.IsNullOrEmpty(evt.TextDelta))
                {
                    yield return new ChatStreamChunkDto(
                        "token",
                        Delta: evt.TextDelta,
                        Provider: evt.Provider);
                }

                if (evt.TotalTokens.HasValue && evt.TotalTokens.Value > 0)
                {
                    totalTokens = evt.TotalTokens.Value;
                }
            }

            if (totalTokens > 0)
            {
                await _tokenBudgetService.RecordTokenUsageAsync(clientKey, totalTokens, cancellationToken);
            }

            yield return new ChatStreamChunkDto(
                "done",
                Sources: sources,
                TokensUsed: totalTokens,
                Provider: provider);
        }

        private async Task<(string SystemInstruction, List<string> Sources)> PrepareRagContextAsync(
            string question,
            string clientKey,
            CancellationToken cancellationToken)
        {
            if (await _tokenBudgetService.IsRateLimitedAsync(clientKey, cancellationToken: cancellationToken))
            {
                throw new RateLimitExceededException("Rate limit reached. Please wait a minute before asking another question.");
            }

            if (!await _tokenBudgetService.HasAvailableTokenBudgetAsync(clientKey, cancellationToken: cancellationToken))
            {
                throw new RateLimitExceededException("Daily AI query limit reached for your session.");
            }

            var queryVector = await _embeddingService.GetEmbeddingAsync(
                question,
                EmbeddingTaskType.RetrievalQuery,
                cancellationToken);

            var relevantChunks = await _documentRepository.SearchSimilarChunksAsync(queryVector, topK: 4, cancellationToken);

            var contextBuilder = new StringBuilder();
            var sources = new List<string>();

            foreach (var chunk in relevantChunks)
            {
                contextBuilder.AppendLine($"--- [Document: {chunk.DocumentName}, Page: {chunk.PageNumber}] ---");
                contextBuilder.AppendLine(chunk.Content);
                contextBuilder.AppendLine();

                var sourceLabel = $"{chunk.DocumentName} (Page {chunk.PageNumber})";
                if (!sources.Contains(sourceLabel)) sources.Add(sourceLabel);
            }

            var systemInstruction =
                "You are an accurate user guide assistant for KymWants. " +
                "Answer the user's question using ONLY the provided context snippets below. " +
                "If the answer is not contained in the context, politely state that the information isn't available in the guide.\n\n" +
                $"CONTEXT:\n{contextBuilder}";

            return (systemInstruction, sources);
        }
    }
}
