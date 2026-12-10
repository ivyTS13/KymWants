namespace KymWantsAPI.Infrastructure.Options
{
    public sealed class GeminiOptions
    {
        public const string SectionName = "Gemini";

        public string ApiKey { get; set; } = string.Empty;

        public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/";

        public string ChatModel { get; set; } = "gemini-3.5-flash-lite";

        public string EmbeddingModel { get; set; } = "gemini-embedding-001";

        public int EmbeddingDimension { get; set; } = 1024;

        public static string NormalizeModelId(string? model, string fallback)
        {
            var effective = string.IsNullOrWhiteSpace(model) ? fallback : model.Trim();
            const string prefix = "models/";
            if (effective.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                effective = effective[prefix.Length..].Trim();
            }

            return string.IsNullOrWhiteSpace(effective) ? fallback : effective;
        }

        public static Uri NormalizeBaseUri(string? baseUrl)
        {
            var effective = string.IsNullOrWhiteSpace(baseUrl)
                ? "https://generativelanguage.googleapis.com/v1beta/"
                : baseUrl.Trim();

            if (!effective.EndsWith("/", StringComparison.Ordinal))
            {
                effective += "/";
            }

            return new Uri(effective, UriKind.Absolute);
        }
    }
}
