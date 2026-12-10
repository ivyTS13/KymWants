using FluentAssertions;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Domain.Models;
using KymWantsAPI.Infrastructure.Options;
using KymWantsAPI.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace KymWantsAPI.IntegrationTests
{
    public class LlmResilienceAndStreamingTests : IClassFixture<ApiFactory>
    {
        private readonly ApiFactory _factory;

        public LlmResilienceAndStreamingTests(ApiFactory factory)
        {
            _factory = factory;
            _factory.Chat.ClearReceivedCalls();
        }

        [Fact]
        public void ProviderCircuitBreaker_TransitionsClosedOpenHalfOpenClosed_AndReopensOnProbeFailure()
        {
            var fakeTime = new MutableTimeProvider(new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero));
            var options = OptionsFactory.Create(new LlmResilienceOptions
            {
                FailureThreshold = 2,
                BreakDurationSeconds = 30
            });

            var breaker = new ProviderCircuitBreaker(options, NullLogger<ProviderCircuitBreaker>.Instance, fakeTime);
            breaker.State.Should().Be(CircuitState.Closed);

            // First failure keeps circuit Closed
            breaker.TryAcquireExecution(out var probe1).Should().BeTrue();
            probe1.Should().BeFalse();
            breaker.RecordFailure(probe1, new HttpRequestException("503"));
            breaker.State.Should().Be(CircuitState.Closed);

            // Second consecutive failure opens circuit for 30s
            breaker.TryAcquireExecution(out var probe2).Should().BeTrue();
            breaker.RecordFailure(probe2, new HttpRequestException("503"));
            breaker.State.Should().Be(CircuitState.Open);

            // Fast-fail while Open
            breaker.TryAcquireExecution(out _).Should().BeFalse();

            // Advance past break duration -> HalfOpen allows single probe
            fakeTime.Advance(TimeSpan.FromSeconds(31));
            breaker.State.Should().Be(CircuitState.HalfOpen);

            breaker.TryAcquireExecution(out var halfOpenProbe).Should().BeTrue();
            halfOpenProbe.Should().BeTrue();
            // Concurrent caller while probe in flight fast-falls back
            breaker.TryAcquireExecution(out _).Should().BeFalse();

            // Aborted probe releases lock without tripping or closing
            breaker.ReleaseAbortedProbe(halfOpenProbe);
            breaker.State.Should().Be(CircuitState.HalfOpen);

            // Failed probe reopens circuit immediately
            breaker.TryAcquireExecution(out var failedProbe).Should().BeTrue();
            failedProbe.Should().BeTrue();
            breaker.RecordFailure(failedProbe, new HttpRequestException("502"));
            breaker.State.Should().Be(CircuitState.Open);

            // Advance again and succeed probe -> closes circuit
            fakeTime.Advance(TimeSpan.FromSeconds(31));
            breaker.TryAcquireExecution(out var recoveryProbe).Should().BeTrue();
            recoveryProbe.Should().BeTrue();
            breaker.RecordSuccess();
            breaker.State.Should().Be(CircuitState.Closed);
        }

        [Fact]
        public async Task GroqTextClient_GenerateAsync_SendsOnDemandAndJsonFormat_AndParsesUsage()
        {
            var responseJson = JsonSerializer.Serialize(new
            {
                choices = new[]
                {
                    new { message = new { content = "{\"answer\":\"Pho\"}" } }
                },
                usage = new { total_tokens = 91 }
            });

            var handler = new RecordingHttpHandler(HttpStatusCode.OK, responseJson, "application/json");
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = GroqOptions.NormalizeBaseUri(null)
            };
            var options = OptionsFactory.Create(new GroqOptions
            {
                ApiKey = "groq-test-key",
                ChatModel = "openai/gpt-oss-20b",
                ServiceTier = "on_demand"
            });

            var sut = new GroqTextClient(httpClient, options, NullLogger<GroqTextClient>.Instance);
            var result = await sut.GenerateAsync("Return JSON", "Pick soup", expectJson: true);

            result.Text.Should().Be("{\"answer\":\"Pho\"}");
            result.TotalTokens.Should().Be(91);
            result.Provider.Should().Be("groq");

            handler.LastRequestUri!.AbsolutePath.Should().EndWith("/chat/completions");
            handler.LastAuthorizationHeader.Should().Be("Bearer groq-test-key");

            using var sentDoc = JsonDocument.Parse(handler.LastRequestBody!);
            sentDoc.RootElement.GetProperty("model").GetString().Should().Be("openai/gpt-oss-20b");
            sentDoc.RootElement.GetProperty("service_tier").GetString().Should().Be("on_demand");
            sentDoc.RootElement.GetProperty("response_format").GetProperty("type").GetString().Should().Be("json_object");
        }

        [Fact]
        public async Task GroqTextClient_StreamGenerateAsync_IgnoresReasoningDeltas_AndReadsXGroqUsage()
        {
            var sseBody = string.Join("\n", new[]
            {
                "data: {\"choices\":[{\"delta\":{\"reasoning\":\"internal thoughts\"}}]}",
                "data: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}",
                "data: {\"choices\":[{\"delta\":{\"content\":\"world!\"}}]}",
                "data: {\"choices\":[],\"x_groq\":{\"usage\":{\"total_tokens\":48}}}",
                "data: [DONE]",
                ""
            });

            var handler = new RecordingHttpHandler(HttpStatusCode.OK, sseBody, "text/event-stream");
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = GroqOptions.NormalizeBaseUri(null)
            };
            var options = OptionsFactory.Create(new GroqOptions
            {
                ApiKey = "groq-test-key",
                ChatModel = "openai/gpt-oss-20b",
                ServiceTier = "on_demand"
            });

            var sut = new GroqTextClient(httpClient, options, NullLogger<GroqTextClient>.Instance);
            var events = new List<LlmStreamEvent>();

            await foreach (var evt in sut.StreamGenerateAsync("Guide system", "Hi"))
            {
                events.Add(evt);
            }

            events.Where(e => !e.IsCompleted).Select(e => e.TextDelta).Should().Equal("Hello ", "world!");
            var completed = events.Single(e => e.IsCompleted);
            completed.TotalTokens.Should().Be(48);
            completed.Provider.Should().Be("groq");

            using var sentDoc = JsonDocument.Parse(handler.LastRequestBody!);
            sentDoc.RootElement.GetProperty("stream").GetBoolean().Should().BeTrue();
            sentDoc.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean().Should().BeTrue();
        }

        [Fact]
        public async Task GeminiTextClient_StreamGenerateAsync_SkipsThoughtParts_AndParsesUsageMetadata()
        {
            var chunk1 = JsonSerializer.Serialize(new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new object[]
                            {
                                new { thought = true, text = "hidden step" },
                                new { text = "Click " }
                            }
                        }
                    }
                }
            });
            var chunk2 = JsonSerializer.Serialize(new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new[] { new { text = "Spin!" } }
                        },
                        finishReason = "STOP"
                    }
                },
                usageMetadata = new { totalTokenCount = 55 }
            });
            var sseBody = $"data: {chunk1}\n\ndata: {chunk2}\n\n";

            var handler = new RecordingHttpHandler(HttpStatusCode.OK, sseBody, "text/event-stream");
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = GeminiOptions.NormalizeBaseUri(null)
            };
            var options = OptionsFactory.Create(new GeminiOptions
            {
                ApiKey = "gemini-test-key",
                ChatModel = "gemini-3.5-flash-lite"
            });

            var sut = new GeminiTextClient(httpClient, options, NullLogger<GeminiTextClient>.Instance);
            var events = new List<LlmStreamEvent>();

            await foreach (var evt in sut.StreamGenerateAsync("Guide", "How?"))
            {
                events.Add(evt);
            }

            handler.LastRequestUri!.PathAndQuery.Should().EndWith("/models/gemini-3.5-flash-lite:streamGenerateContent?alt=sse");
            handler.LastApiKeyHeader.Should().Be("gemini-test-key");

            events.Where(e => !e.IsCompleted).Select(e => e.TextDelta).Should().Equal("Click ", "Spin!");
            var completed = events.Single(e => e.IsCompleted);
            completed.TotalTokens.Should().Be(55);
            completed.Provider.Should().Be("gemini");
        }

        [Fact]
        public async Task ResilientLlmTextClient_FallsBackToGroqOnUnaryAndPreStreamFailure_ButNotMidStream()
        {
            var fakeTime = new MutableTimeProvider(DateTimeOffset.UtcNow);
            var breaker = new ProviderCircuitBreaker(
                OptionsFactory.Create(new LlmResilienceOptions { FailureThreshold = 1, BreakDurationSeconds = 60 }),
                NullLogger<ProviderCircuitBreaker>.Instance,
                fakeTime);

            var gemini = Substitute.For<IGeminiLlmProvider>();
            gemini.IsConfigured.Returns(true);
            gemini.GenerateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns<LlmGenerationResult>(_ => throw new HttpRequestException("429 Quota", null, HttpStatusCode.TooManyRequests));

            var groq = Substitute.For<IGroqLlmProvider>();
            groq.IsConfigured.Returns(true);
            groq.GenerateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(new LlmGenerationResult("Fallback answer", 33, "groq"));
            groq.StreamGenerateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(SingleChunkStream("Groq ", "stream", 41));

            var sut = new ResilientLlmTextClient(gemini, groq, breaker, NullLogger<ResilientLlmTextClient>.Instance);

            // 1. Unary failure trips breaker (threshold=1) and falls back to Groq
            var unaryResult = await sut.GenerateAsync("sys", "q");
            unaryResult.Text.Should().Be("Fallback answer");
            unaryResult.Provider.Should().Be("groq");
            breaker.State.Should().Be(CircuitState.Open);

            // 2. While Open, streaming bypasses Gemini and uses Groq immediately
            var streamed = new List<LlmStreamEvent>();
            await foreach (var evt in sut.StreamGenerateAsync("sys", "q"))
            {
                streamed.Add(evt);
            }
            streamed.Where(e => !e.IsCompleted).Select(e => e.TextDelta).Should().Equal("Groq ", "stream");
            gemini.DidNotReceiveWithAnyArgs().StreamGenerateAsync(default!, default!, default, default);

            // 3. Advance time -> HalfOpen probe fails mid-stream AFTER emitting text -> must NOT fall back to Groq
            fakeTime.Advance(TimeSpan.FromSeconds(61));
            gemini.StreamGenerateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(MidStreamFailingGeminiStream());

            groq.ClearReceivedCalls();
            var midStreamAct = async () =>
            {
                await foreach (var _ in sut.StreamGenerateAsync("sys", "q"))
                {
                }
            };

            await midStreamAct.Should().ThrowAsync<HttpRequestException>().WithMessage("*mid-stream*");
            groq.DidNotReceiveWithAnyArgs().StreamGenerateAsync(default!, default!, default, default);
            breaker.State.Should().Be(CircuitState.Open);
        }

        [Fact]
        public async Task RagChatService_AskStreamAsync_EmitsMetaTokenDone_AndRecordsTokens()
        {
            var embeddingService = Substitute.For<IEmbeddingService>();
            var queryVector = new float[] { 0.5f, 0.5f };
            embeddingService.GetEmbeddingAsync("How?", EmbeddingTaskType.RetrievalQuery, Arg.Any<CancellationToken>())
                .Returns(queryVector);

            var docRepo = Substitute.For<IDocumentRepository>();
            docRepo.SearchSimilarChunksAsync(queryVector, 4, Arg.Any<CancellationToken>())
                .Returns(new List<DocumentChunk>
                {
                    new() { DocumentName = "Guide.pdf", PageNumber = 2, Content = "Use the Mine tab." }
                });

            var budget = Substitute.For<ITokenBudgetService>();
            budget.IsRateLimitedAsync("user:sse", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);
            budget.HasAvailableTokenBudgetAsync("user:sse", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

            var llmClient = Substitute.For<ILlmTextClient>();
            llmClient.StreamGenerateAsync(Arg.Any<string>(), "How?", false, Arg.Any<CancellationToken>())
                .Returns(SingleChunkStream("Use ", "Mine!", 72, "gemini"));

            var sut = new RagChatService(embeddingService, docRepo, budget, llmClient, NullLogger<RagChatService>.Instance);

            var chunks = new List<ChatStreamChunkDto>();
            await foreach (var chunk in sut.AskStreamAsync("How?", "user:sse"))
            {
                chunks.Add(chunk);
            }

            chunks.Select(c => c.Type).Should().Equal("meta", "token", "token", "done");
            chunks[0].Sources.Should().Equal("Guide.pdf (Page 2)");
            chunks[1].Delta.Should().Be("Use ");
            chunks[2].Delta.Should().Be("Mine!");
            chunks[3].TokensUsed.Should().Be(72);
            chunks[3].Provider.Should().Be("gemini");
            await budget.Received(1).RecordTokenUsageAsync("user:sse", 72, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task ChatController_AskStream_StreamsSseEvents_AndMapsRateLimitTo429BeforeHeaders()
        {
            _factory.Chat.AskStreamAsync("How?", Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(MockSseChunks());

            var client = _factory.CreateAuthenticatedClient(Guid.NewGuid(), "u@user.com");
            var response = await client.PostAsJsonAsync("/api/chat/ask/stream", new { question = "How?" });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");
            response.Headers.GetValues("X-Accel-Buffering").Should().Contain("no");

            var body = await response.Content.ReadAsStringAsync();
            body.Should().Contain("event: meta");
            body.Should().Contain("event: token");
            body.Should().Contain("\"delta\":\"Hello\"");
            body.Should().Contain("event: done");
            body.Should().Contain("\"provider\":\"groq\"");

            // Pre-stream 429 must still return ProblemDetails before SSE headers
            _factory.Chat.AskStreamAsync("Limit?", Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(RateLimitedStream());

            var limitedResponse = await client.PostAsJsonAsync("/api/chat/ask/stream", new { question = "Limit?" });
            limitedResponse.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            limitedResponse.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        }

        private static async IAsyncEnumerable<LlmStreamEvent> SingleChunkStream(
            string part1,
            string part2,
            int totalTokens,
            string provider = "groq")
        {
            yield return new LlmStreamEvent(part1, null, provider);
            await Task.Yield();
            yield return new LlmStreamEvent(part2, null, provider);
            yield return new LlmStreamEvent(null, totalTokens, provider, IsCompleted: true);
        }

        private static async IAsyncEnumerable<LlmStreamEvent> MidStreamFailingGeminiStream()
        {
            yield return new LlmStreamEvent("Partial", null, "gemini");
            await Task.Yield();
            throw new HttpRequestException("Gemini failed mid-stream", null, HttpStatusCode.BadGateway);
        }

        private static async IAsyncEnumerable<ChatStreamChunkDto> MockSseChunks(
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return new ChatStreamChunkDto("meta", Sources: new List<string> { "Guide.pdf (Page 1)" });
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return new ChatStreamChunkDto("token", Delta: "Hello", Provider: "groq");
            yield return new ChatStreamChunkDto("done", Sources: new List<string> { "Guide.pdf (Page 1)" }, TokensUsed: 15, Provider: "groq");
        }

        private static async IAsyncEnumerable<ChatStreamChunkDto> RateLimitedStream()
        {
            await Task.CompletedTask;
            throw new RateLimitExceededException("Daily AI query limit reached for your session.");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }

        private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
        {
            private DateTimeOffset _utcNow = initialUtc;
            public override DateTimeOffset GetUtcNow() => _utcNow;
            public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
        }

        private sealed class RecordingHttpHandler(HttpStatusCode statusCode, string responseBody, string mediaType) : HttpMessageHandler
        {
            public Uri? LastRequestUri { get; private set; }
            public string? LastApiKeyHeader { get; private set; }
            public string? LastAuthorizationHeader { get; private set; }
            public string? LastRequestBody { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequestUri = request.RequestUri;
                LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                    ? values.FirstOrDefault()
                    : null;
                LastAuthorizationHeader = request.Headers.Authorization?.ToString();
                LastRequestBody = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : null;

                return new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(responseBody, Encoding.UTF8, mediaType)
                };
            }
        }
    }
}
