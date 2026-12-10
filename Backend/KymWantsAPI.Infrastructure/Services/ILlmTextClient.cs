namespace KymWantsAPI.Infrastructure.Services
{
    public sealed record LlmGenerationResult(string Text, int TotalTokens, string Provider);

    public sealed record LlmStreamEvent(
        string? TextDelta,
        int? TotalTokens,
        string Provider,
        bool IsCompleted = false);

    public interface ILlmTextClient
    {
        Task<LlmGenerationResult> GenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            CancellationToken cancellationToken = default);

        IAsyncEnumerable<LlmStreamEvent> StreamGenerateAsync(
            string systemInstruction,
            string userPrompt,
            bool expectJson = false,
            CancellationToken cancellationToken = default);
    }

    public interface IGeminiLlmProvider : ILlmTextClient
    {
        bool IsConfigured { get; }
    }

    public interface IGroqLlmProvider : ILlmTextClient
    {
        bool IsConfigured { get; }
    }
}
