using FluentAssertions;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Domain.Models;
using KymWantsAPI.Infrastructure.Options;
using KymWantsAPI.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace KymWantsAPI.IntegrationTests
{
    public class GeminiServicesTests
    {
        [Fact]
        public async Task EmbeddingService_SendsExpectedGeminiPayload_AndNormalizesVector()
        {
            var rawValues = Enumerable.Range(1, 1024).Select(i => (float)i).ToArray();
            var responseJson = JsonSerializer.Serialize(new
            {
                embedding = new { values = rawValues }
            });

            var handler = new RecordingHandler(HttpStatusCode.OK, responseJson);
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/")
            };
            var options = OptionsFactory.Create(new GeminiOptions
            {
                ApiKey = "gemini-test-key",
                EmbeddingModel = "models/gemini-embedding-001",
                EmbeddingDimension = 1024
            });

            var sut = new EmbeddingService(httpClient, options, NullLogger<EmbeddingService>.Instance);

            var vector = await sut.GetEmbeddingAsync("How do I host a group poll?", EmbeddingTaskType.RetrievalDocument);

            handler.CallCount.Should().Be(1);
            handler.LastRequestUri!.AbsolutePath.Should().EndWith("/models/gemini-embedding-001:embedContent");
            handler.LastRequestUri.Query.Should().NotContain("key=");
            handler.LastApiKeyHeader.Should().Be("gemini-test-key");

            using var sentDoc = JsonDocument.Parse(handler.LastRequestBody!);
            sentDoc.RootElement.GetProperty("model").GetString().Should().Be("models/gemini-embedding-001");
            sentDoc.RootElement.GetProperty("taskType").GetString().Should().Be("RETRIEVAL_DOCUMENT");
            sentDoc.RootElement.GetProperty("outputDimensionality").GetInt32().Should().Be(1024);
            sentDoc.RootElement.GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString()
                .Should().Be("How do I host a group poll?");

            vector.Should().HaveCount(1024);
            var l2Norm = Math.Sqrt(vector.Sum(v => (double)v * v));
            l2Norm.Should().BeApproximately(1.0, 1e-5);
        }

        [Fact]
        public async Task EmbeddingService_ThrowsWhenDimensionMismatches()
        {
            var wrongValues = Enumerable.Repeat(0.5f, 768).ToArray();
            var responseJson = JsonSerializer.Serialize(new
            {
                embedding = new { values = wrongValues }
            });

            var handler = new RecordingHandler(HttpStatusCode.OK, responseJson);
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/")
            };
            var options = OptionsFactory.Create(new GeminiOptions
            {
                ApiKey = "gemini-test-key",
                EmbeddingModel = "gemini-embedding-001",
                EmbeddingDimension = 1024
            });

            var sut = new EmbeddingService(httpClient, options, NullLogger<EmbeddingService>.Instance);

            var act = () => sut.GetEmbeddingAsync("Hello", EmbeddingTaskType.RetrievalQuery);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*768*1024*");
        }

        [Fact]
        public async Task EmbeddingService_ThrowsWhenApiKeyMissing_WithoutHttpCall()
        {
            var handler = new RecordingHandler(HttpStatusCode.OK, "{}");
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/")
            };
            var options = OptionsFactory.Create(new GeminiOptions
            {
                ApiKey = "   ",
                EmbeddingModel = "gemini-embedding-001"
            });

            var sut = new EmbeddingService(httpClient, options, NullLogger<EmbeddingService>.Instance);

            var act = () => sut.GetEmbeddingAsync("Hello", EmbeddingTaskType.RetrievalQuery);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*Gemini:ApiKey*");
            handler.CallCount.Should().Be(0);
        }

        [Fact]
        public async Task GeminiTextClient_SkipsThoughtParts_AndParsesUsageMetadata()
        {
            var responseJson = JsonSerializer.Serialize(new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new object[]
                            {
                                new { thought = true, text = "internal chain-of-thought reasoning" },
                                new { text = "Final " },
                                new { text = "answer" }
                            }
                        }
                    }
                },
                usageMetadata = new
                {
                    promptTokenCount = 10,
                    candidatesTokenCount = 5,
                    totalTokenCount = 87
                }
            });

            var handler = new RecordingHandler(HttpStatusCode.OK, responseJson);
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/")
            };
            var options = OptionsFactory.Create(new GeminiOptions
            {
                ApiKey = "gemini-test-key",
                ChatModel = "gemini-3.5-flash-lite"
            });

            var sut = new GeminiTextClient(httpClient, options, NullLogger<GeminiTextClient>.Instance);

            var result = await sut.GenerateAsync("System rule", "User prompt", expectJson: false);

            result.Text.Should().Be("Final answer");
            result.TotalTokens.Should().Be(87);
            handler.LastRequestUri!.AbsolutePath.Should().EndWith("/models/gemini-3.5-flash-lite:generateContent");
            handler.LastApiKeyHeader.Should().Be("gemini-test-key");

            using var sentDoc = JsonDocument.Parse(handler.LastRequestBody!);
            sentDoc.RootElement.TryGetProperty("generationConfig", out _).Should().BeFalse();
            sentDoc.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()
                .Should().Be("System rule");
        }

        [Fact]
        public async Task RagChatService_EmbedsWithRetrievalQuery_CallsGemini_AndRecordsTokens()
        {
            var embeddingService = Substitute.For<IEmbeddingService>();
            var queryVector = new float[] { 0.25f, 0.75f };
            embeddingService
                .GetEmbeddingAsync("How do I spin?", EmbeddingTaskType.RetrievalQuery, Arg.Any<CancellationToken>())
                .Returns(queryVector);

            var docRepo = Substitute.For<IDocumentRepository>();
            docRepo.SearchSimilarChunksAsync(queryVector, 4, Arg.Any<CancellationToken>())
                .Returns(new List<DocumentChunk>
                {
                    new() { DocumentName = "Guide.pdf", PageNumber = 3, Content = "Click Spin the Wheel." },
                    new() { DocumentName = "Guide.pdf", PageNumber = 3, Content = "Select at least 1 dish." }
                });

            var budget = Substitute.For<ITokenBudgetService>();
            budget.IsRateLimitedAsync("user:rag", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);
            budget.HasAvailableTokenBudgetAsync("user:rag", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

            var llmClient = Substitute.For<ILlmTextClient>();
            llmClient.GenerateAsync(
                    Arg.Is<string>(s => s.Contains("Click Spin the Wheel.") && s.Contains("Guide.pdf")),
                    "How do I spin?",
                    false,
                    Arg.Any<CancellationToken>())
                .Returns(new LlmGenerationResult("Select a dish and click Spin the Wheel.", 64, "gemini"));

            var sut = new RagChatService(
                embeddingService,
                docRepo,
                budget,
                llmClient,
                NullLogger<RagChatService>.Instance);

            var response = await sut.AskAsync("How do I spin?", "user:rag");

            response.Answer.Should().Be("Select a dish and click Spin the Wheel.");
            response.Sources.Should().Equal("Guide.pdf (Page 3)");
            response.TokensUsed.Should().Be(64);
            await embeddingService.Received(1)
                .GetEmbeddingAsync("How do I spin?", EmbeddingTaskType.RetrievalQuery, Arg.Any<CancellationToken>());
            await budget.Received(1)
                .RecordTokenUsageAsync("user:rag", 64, Arg.Any<CancellationToken>());
        }

        private sealed class RecordingHandler(HttpStatusCode statusCode, string responseBody) : HttpMessageHandler
        {
            public int CallCount { get; private set; }
            public Uri? LastRequestUri { get; private set; }
            public string? LastApiKeyHeader { get; private set; }
            public string? LastRequestBody { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                LastRequestUri = request.RequestUri;
                LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                    ? values.FirstOrDefault()
                    : null;
                LastRequestBody = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : null;

                return new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
                };
            }
        }
    }
}
