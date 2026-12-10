namespace KymWantsAPI.Infrastructure.Options
{
    public sealed class LlmResilienceOptions
    {
        public const string SectionName = "LlmResilience";

        public int FailureThreshold { get; set; } = 3;

        public int BreakDurationSeconds { get; set; } = 60;
    }
}
