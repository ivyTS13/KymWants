namespace KymWantsAPI.Infrastructure.Options
{
    public sealed class GroqOptions
    {
        public const string SectionName = "Groq";

        public string ApiKey { get; set; } = string.Empty;

        public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1/";

        public string ChatModel { get; set; } = "openai/gpt-oss-20b";

        public string ServiceTier { get; set; } = "on_demand";

        public static Uri NormalizeBaseUri(string? baseUrl)
        {
            var effective = string.IsNullOrWhiteSpace(baseUrl)
                ? "https://api.groq.com/openai/v1/"
                : baseUrl.Trim();

            if (!effective.EndsWith("/", StringComparison.Ordinal))
            {
                effective += "/";
            }

            return new Uri(effective, UriKind.Absolute);
        }
    }
}
