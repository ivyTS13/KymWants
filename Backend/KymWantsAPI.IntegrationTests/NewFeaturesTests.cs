using FluentAssertions;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Application.Validators;
using KymWantsAPI.Domain.Models;
using KymWantsAPI.Infrastructure.Options;
using KymWantsAPI.Infrastructure.Services;
using Mapster;
using MapsterMapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using StackExchange.Redis;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace KymWantsAPI.IntegrationTests
{
    public class NewFeaturesTests : IClassFixture<ApiFactory>
    {
        private readonly ApiFactory _factory;
        private readonly Guid _userId = Guid.NewGuid();

        public NewFeaturesTests(ApiFactory factory)
        {
            _factory = factory;
            _factory.Collections.ClearReceivedCalls();
            _factory.SpinHistory.ClearReceivedCalls();
            _factory.Concierge.ClearReceivedCalls();
        }

        [Fact]
        public async Task SharedCollectionById_IsAvailableAnonymously()
        {
            var id = Guid.NewGuid();
            _factory.Collections.GetSharedByIdAsync(id, Arg.Any<CancellationToken>())
                .Returns(new CollectionResponseDto(id, "Street Food", true, "Chef", new List<DishResponseDto>()));

            var response = await _factory.CreateApiClient().GetAsync($"/api/collections/shared/{id}");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("name").GetString().Should().Be("Street Food");
        }

        [Fact]
        public async Task CreateFromList_RequiresAuth_AndReturnsCreated()
        {
            var unauth = await _factory.CreateApiClient().PostAsJsonAsync(
                "/api/collections/from-list",
                new CreateCollectionFromListDto("List", false, new List<BulkDishItemDto> { new("Pho") }));
            unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            var createdId = Guid.NewGuid();
            _factory.Collections.CreateFromListAsync(Arg.Any<CreateCollectionFromListDto>(), _userId, Arg.Any<CancellationToken>())
                .Returns(new CollectionResponseDto(createdId, "List", false, "Me", new List<DishResponseDto>()));

            var client = _factory.CreateAuthenticatedClient(_userId, "u@user.com");
            var response = await client.PostAsJsonAsync(
                "/api/collections/from-list",
                new CreateCollectionFromListDto("List", false, new List<BulkDishItemDto> { new("Pho") }));

            response.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        [Fact]
        public async Task ForkCollection_ReturnsCreated_ForAuthenticatedUser()
        {
            var sourceId = Guid.NewGuid();
            var forkedId = Guid.NewGuid();
            _factory.Collections.ForkAsync(sourceId, _userId, Arg.Any<CancellationToken>())
                .Returns(new CollectionResponseDto(forkedId, "Forked (Copy)", false, "Me", new List<DishResponseDto>()));

            var client = _factory.CreateAuthenticatedClient(_userId, "u@user.com");
            var response = await client.PostAsync($"/api/collections/{sourceId}/fork", null);

            response.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        [Fact]
        public async Task SpinHistoryEndpoints_RecordAndListHistory()
        {
            var itemId = Guid.NewGuid();
            _factory.SpinHistory.RecordAsync(Arg.Any<RecordSpinHistoryDto>(), _userId, Arg.Any<CancellationToken>())
                .Returns(new SpinHistoryItemDto(itemId, null, null, "Ramen", "Main Course", DateTime.UtcNow));
            _factory.SpinHistory.GetMyHistoryAsync(_userId, 20, Arg.Any<CancellationToken>())
                .Returns(new List<SpinHistoryItemDto>
                {
                    new(itemId, null, null, "Ramen", "Main Course", DateTime.UtcNow)
                });

            var client = _factory.CreateAuthenticatedClient(_userId, "u@user.com");

            var postRes = await client.PostAsJsonAsync("/api/spinhistory", new RecordSpinHistoryDto(null, null, "Ramen", "Main Course"));
            postRes.StatusCode.Should().Be(HttpStatusCode.OK);

            var getRes = await client.GetAsync("/api/spinhistory/me");
            getRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var list = await getRes.Content.ReadFromJsonAsync<JsonElement>();
            list.GetArrayLength().Should().Be(1);
        }

        [Fact]
        public async Task ConciergeEndpoints_ReturnRecommendationsAndGeneratedCollection()
        {
            var dishId = Guid.NewGuid();
            _factory.Concierge.RecommendFromUserDishesAsync(_userId, "warm noodle soup", Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new ConciergeRecommendResponseDto(
                    "Try Pho!",
                    new List<Guid> { dishId },
                    new List<DishResponseDto> { new(dishId, "Pho", null, "Main Course", null) },
                    42));

            _factory.Concierge.GenerateCollectionAsync(_userId, "rainy comfort food", 5, Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new GenerateCollectionResponseDto(
                    "Rainy Comfort",
                    new List<GeneratedDishPreviewDto> { new("Udon", 1, "Hot soup", 1, 20, new List<string> { "warm" }) },
                    55));

            var client = _factory.CreateAuthenticatedClient(_userId, "u@user.com");

            var recRes = await client.PostAsJsonAsync("/api/chat/recommend", new ConciergeRecommendRequestDto("warm noodle soup"));
            recRes.StatusCode.Should().Be(HttpStatusCode.OK);

            var genRes = await client.PostAsJsonAsync("/api/chat/generate-collection", new GenerateCollectionRequestDto("rainy comfort food", 5));
            genRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public async Task FoodConciergeService_ParsesRecommendations_AndFiltersUnknownIds()
        {
            var collectionRepo = Substitute.For<ICollectionRepository>();
            var historyRepo = Substitute.For<ISpinHistoryRepository>();
            var budget = Substitute.For<ITokenBudgetService>();
            budget.IsRateLimitedAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);
            budget.HasAvailableTokenBudgetAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

            var validDishId = Guid.NewGuid();
            var unknownDishId = Guid.NewGuid();
            collectionRepo.GetAllByUserAsync(_userId, Arg.Any<CancellationToken>()).Returns(new List<Collection>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    Name = "Favorites",
                    UserId = _userId,
                    CollectionDishes = new List<CollectionDish>
                    {
                        new() { Dish = new Dish { Id = validDishId, Name = "Pho", Category = new Category { Id = 1, Name = "Main Course" } } }
                    }
                }
            });
            historyRepo.GetRecentByUserAsync(_userId, 10, Arg.Any<CancellationToken>()).Returns(new List<SpinHistory>());

            var geminiPayload = JsonSerializer.Serialize(new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new[]
                            {
                                new
                                {
                                    text = $"```json\n{{\"answer\":\"Go for Pho!\",\"recommendedDishIds\":[\"{validDishId}\",\"{unknownDishId}\"]}}\n```"
                                }
                            }
                        }
                    }
                },
                usageMetadata = new { totalTokenCount = 123 }
            });

            var handler = new StubHttpHandler(geminiPayload);
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/")
            };
            var geminiOptions = Microsoft.Extensions.Options.Options.Create(new GeminiOptions
            {
                ApiKey = "gemini-test-key",
                ChatModel = "gemini-3.5-flash-lite"
            });
            var geminiClient = new GeminiTextClient(httpClient, geminiOptions, NullLogger<GeminiTextClient>.Instance);

            var configMap = new TypeAdapterConfig();
            configMap.Scan(typeof(Application.Mappings.CollectionMappingConfig).Assembly);
            var mapper = new Mapper(configMap);

            var sut = new FoodConciergeService(
                collectionRepo,
                historyRepo,
                budget,
                mapper,
                geminiClient,
                NullLogger<FoodConciergeService>.Instance,
                new ConciergeRecommendRequestDtoValidator(),
                new GenerateCollectionRequestDtoValidator());

            var result = await sut.RecommendFromUserDishesAsync(_userId, "Something warm", "user:test");

            handler.LastRequestUri.Should().NotBeNull();
            handler.LastRequestUri!.AbsolutePath.Should().EndWith("/models/gemini-3.5-flash-lite:generateContent");
            handler.LastRequestUri.Query.Should().NotContain("key=");
            handler.LastApiKeyHeader.Should().Be("gemini-test-key");

            using var sentJson = JsonDocument.Parse(handler.LastRequestBody!);
            sentJson.RootElement
                .GetProperty("generationConfig")
                .GetProperty("responseMimeType")
                .GetString()
                .Should()
                .Be("application/json");

            result.Answer.Should().Be("Go for Pho!");
            result.RecommendedDishIds.Should().Equal(validDishId);
            result.TokensUsed.Should().Be(123);
            await budget.Received(1).RecordTokenUsageAsync("user:test", 123, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task SpinRoomStore_EnforcesPasscode_HostApproval_Votes_AndCleanup()
        {
            var redis = Substitute.For<IConnectionMultiplexer>();
            redis.IsConnected.Returns(false);

            var store = new SpinRoomStore(redis, NullLogger<SpinRoomStore>.Instance);
            var dish1 = new DishResponseDto(Guid.NewGuid(), "Pho", null, "Main Course", null);
            var dish2 = new DishResponseDto(Guid.NewGuid(), "Tacos", null, "Main Course", null);
            var collection = new CollectionResponseDto(Guid.NewGuid(), "Dinner", false, "Host", new List<DishResponseDto> { dish1, dish2 });

            var created = await store.CreateRoomAsync(collection, "conn-host", "Host", _userId);
            created.RoomCode.Should().HaveLength(6);
            created.Passcode.Should().MatchRegex(@"^\d{6}$");

            // Wrong passcode is rejected
            var badPasscodeAct = () => store.RequestJoinAsync(created.RoomCode, "000000", "conn-guest", "Alice");
            await badPasscodeAct.Should().ThrowAsync<ForbiddenException>();

            // Valid passcode enters PendingApproval lobby
            var pending = await store.RequestJoinAsync(created.RoomCode, created.Passcode!, "conn-guest", "Alice");
            pending.Status.Should().Be("PendingApproval");
            pending.RequestId.Should().NotBeNullOrWhiteSpace();

            // Unapproved guest cannot vote yet
            var unapprovedVote = await store.ToggleVoteAsync(created.RoomCode, "conn-guest", dish1.Id);
            unapprovedVote.Should().BeNull();

            // Host admits guest; guest snapshot must NOT expose passcode or pending requests
            var decision = await store.RespondToJoinRequestAsync(created.RoomCode, "conn-host", _userId, pending.RequestId!, approve: true);
            decision.Approved.Should().BeTrue();
            decision.GuestSnapshot!.Passcode.Should().BeNull();
            decision.GuestSnapshot.PendingRequests.Should().BeNull();
            decision.GuestSnapshot.Participants.Should().HaveCount(2);

            // Both host and guest vote for dish1 (Pho), dish2 (Tacos) gets 0 votes
            await store.ToggleVoteAsync(created.RoomCode, "conn-host", dish1.Id);
            await store.ToggleVoteAsync(created.RoomCode, "conn-guest", dish1.Id);

            var actNonHost = () => store.FinalizePollAsync(created.RoomCode, "conn-guest", null);
            await actNonHost.Should().ThrowAsync<ForbiddenException>();

            var finished = await store.FinalizePollAsync(created.RoomCode, "conn-host", _userId);
            finished!.Result.Should().NotBeNull();
            finished.Result!.WinningDishId.Should().Be(dish1.Id);
            finished.Result.VoteCount.Should().Be(2);
            finished.Result.WasTieBreaker.Should().BeFalse();

            // Closing room removes all state
            var closed = await store.CloseRoomAsync(created.RoomCode, "conn-host", _userId);
            closed.Should().BeTrue();
            (await store.GetRoomAsync(created.RoomCode)).Should().BeNull();
        }

        private sealed class StubHttpHandler(string responseBody) : HttpMessageHandler
        {
            public Uri? LastRequestUri { get; private set; }
            public string? LastApiKeyHeader { get; private set; }
            public string? LastRequestBody { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequestUri = request.RequestUri;
                LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                    ? values.FirstOrDefault()
                    : null;
                LastRequestBody = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : null;

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
                };
            }
        }
    }
}
