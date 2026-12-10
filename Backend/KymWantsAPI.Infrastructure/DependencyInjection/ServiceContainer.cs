using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Infrastructure.KymContext;
using KymWantsAPI.Infrastructure.Options;
using KymWantsAPI.Infrastructure.Repositories;
using KymWantsAPI.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Resend;
using StackExchange.Redis;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

namespace KymWantsAPI.Infrastructure.DependencyInjection
{
    public static class ServiceContainer
    {
        public static IServiceCollection AddInfrastructureService(this IServiceCollection services, IConfiguration config)
        {
            // 1. DbContext
            var defaultConnection = config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Configuration error: 'ConnectionStrings:DefaultConnection' is missing.");

            services.AddDbContext<KymWantsDBContext>(options =>
                options.UseNpgsql(
                    defaultConnection,
                    npgsqlOptions => npgsqlOptions.EnableRetryOnFailure().UseVector()
                ));

            // Services DI
            // Infrastructure & Cache
            services.AddScoped<ICacheService, RedisCacheService>();
            services.AddScoped<IImageStorageService, ImageKitStorageService>();           
            // Repositories
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IDishRepository, DishRepository>();
            services.AddScoped<ICollectionRepository, CollectionRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<IDocumentRepository, DocumentRepository>();
            services.AddScoped<ISpinHistoryRepository, SpinHistoryRepository>();
            // Infrastructure Services & Adapters
            services.AddScoped<IPasswordHasher, Argon2PasswordHasher>();
            services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
            services.AddScoped<IEmailService, ResendEmailService>();
            services.AddScoped<IPdfChunkingService, PdfChunkingService>();
            services.AddSingleton<ITokenBudgetService, TokenBudgetService>();
            services.AddSingleton<ISpinRoomStore, SpinRoomStore>();

            // 2. CORS
            var configuredOrigins = config.GetSection("Frontend:AllowedOrigins").Get<string[]>();
            var redirectUrl = config["Frontend:RedirectUrl"];

            var allowedOrigins = (configuredOrigins != null && configuredOrigins.Length > 0)
                ? configuredOrigins
                : (!string.IsNullOrWhiteSpace(redirectUrl)
                    ? new[] { redirectUrl.TrimEnd('/') }
                    : new[] { "http://localhost:5173" });

            services.AddCors(options =>
            {
                options.AddPolicy("AllowFrontendApps", policy =>
                {
                    policy.WithOrigins(allowedOrigins)
                          .AllowAnyHeader()
                          .AllowAnyMethod()
                          .AllowCredentials(); // Essential for HttpOnly cookies
                });
            });

            // 3. Authentication (JWT + Google OAuth)
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                // Fix cookie behavior for temporary OAuth callback cookies behind HTTPS proxy
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            })
            .AddGoogle(options =>
            {
                options.ClientId = config["Authentication:Google:ClientId"]
                    ?? throw new InvalidOperationException("Configuration error: 'Authentication:Google:ClientId' is missing.");
                options.ClientSecret = config["Authentication:Google:ClientSecret"]
                    ?? throw new InvalidOperationException("Configuration error: 'Authentication:Google:ClientSecret' is missing.");
                options.CallbackPath = "/api/signin-google";
                options.Scope.Add("profile");
                options.Scope.Add("email");

                // CRITICAL: Configure Correlation Cookie settings behind proxy
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;

                options.ClaimActions.MapJsonKey("picture", "picture");

                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect("/api/Auth/google-callback?error=access_denied");
                    return Task.CompletedTask;
                };
            })
            .AddJwtBearer(options =>
            {
                var secret = config["JwtSettings:Secret"]
                    ?? throw new InvalidOperationException("Configuration error: 'JwtSettings:Secret' is missing.");
                var key = Encoding.UTF8.GetBytes(secret);
                string issuer = config["JwtSettings:Issuer"]
                    ?? throw new InvalidOperationException("Configuration error: 'JwtSettings:Issuer' is missing.");
                string audience = config["JwtSettings:Audience"]
                    ?? throw new InvalidOperationException("Configuration error: 'JwtSettings:Audience' is missing.");

                options.RequireHttpsMetadata = true;
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = issuer,
                    ValidAudience = audience,
                    IssuerSigningKey = new SymmetricSecurityKey(key),

                    RoleClaimType = ClaimTypes.Role
                };

                // Extracts JWT from HttpOnly cookie, or SignalR query token on /api/hubs requests
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Cookies.TryGetValue("access_token", out var token))
                        {
                            context.Token = token;
                        }
                        else if (context.HttpContext.Request.Path.StartsWithSegments("/api/hubs") &&
                                 context.Request.Query.TryGetValue("access_token", out var accessToken) &&
                                 !string.IsNullOrEmpty(accessToken))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    }
                };
            });

            // 4. Redis Configuration
            var redisConnString = config.GetConnectionString("RedisConnection") ?? "localhost:6379";
            var redisOptions = ConfigurationOptions.Parse(redisConnString);
            redisOptions.AbortOnConnectFail = false;

            services.AddStackExchangeRedisCache(options =>
            {
                options.ConfigurationOptions = redisOptions;
                options.InstanceName = "KymWants_";
            });

            services.AddSingleton<IConnectionMultiplexer>(sp =>
                ConnectionMultiplexer.Connect(redisOptions));

            // 5. Rate Limiting 
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.OnRejected = (context, _) =>
                {
                    var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                        ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                        : 10;

                    context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString();
                    return ValueTask.CompletedTask;
                };

                options.AddPolicy("StandardLimit", httpContext =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"std:{ResolveRateLimitPartitionKey(httpContext)}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 120,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        }));

                options.AddPolicy("AuthStrictLimit", httpContext =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"auth:{ResolveRateLimitPartitionKey(httpContext, preferUser: false)}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 20,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        }));
            });

            // 6. Enable Forwarded Headers (CRITICAL FOR CLOUDFLARE WORKER PROXY)
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders =
                    ForwardedHeaders.XForwardedFor |
                    ForwardedHeaders.XForwardedHost |
                    ForwardedHeaders.XForwardedProto;

                // Traffic traverses Cloudflare Worker -> Render Proxy -> Kestrel (2 hops)
                options.ForwardLimit = 2;

                // Clear known networks/proxies so ASP.NET Core trusts Cloudflare Worker's headers
                // (protected upstream by X-Origin-Secret middleware)
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });

            // 7. Resend Email
            var resendApiKey = config["Resend:ApiKey"];
            if (!string.IsNullOrWhiteSpace(resendApiKey))
            {
                services.AddResend(options =>
                {
                    options.ApiToken = resendApiKey;
                });
            }

            // 8. Gemini AI, Groq Fallback, Circuit Breaker & Embedding Clients
            services.Configure<GeminiOptions>(config.GetSection(GeminiOptions.SectionName));
            services.PostConfigure<GeminiOptions>(options =>
            {
                if (string.IsNullOrWhiteSpace(options.ApiKey))
                {
                    var envKey = config["GEMINI_API_KEY"];
                    if (!string.IsNullOrWhiteSpace(envKey))
                    {
                        options.ApiKey = envKey.Trim();
                    }
                }
            });

            services.Configure<GroqOptions>(config.GetSection(GroqOptions.SectionName));
            services.PostConfigure<GroqOptions>(options =>
            {
                if (string.IsNullOrWhiteSpace(options.ApiKey))
                {
                    var envKey = config["GROQ_API_KEY"];
                    if (!string.IsNullOrWhiteSpace(envKey))
                    {
                        options.ApiKey = envKey.Trim();
                    }
                }
            });

            services.Configure<LlmResilienceOptions>(config.GetSection(LlmResilienceOptions.SectionName));
            services.AddSingleton<ProviderCircuitBreaker>();

            services.AddHttpClient<IGeminiLlmProvider, GeminiTextClient>((sp, client) =>
            {
                var geminiOptions = sp.GetRequiredService<IOptions<GeminiOptions>>().Value;
                client.BaseAddress = GeminiOptions.NormalizeBaseUri(geminiOptions.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(60);
            });

            services.AddHttpClient<IGroqLlmProvider, GroqTextClient>((sp, client) =>
            {
                var groqOptions = sp.GetRequiredService<IOptions<GroqOptions>>().Value;
                client.BaseAddress = GroqOptions.NormalizeBaseUri(groqOptions.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(60);
            });

            services.AddHttpClient<IEmbeddingService, EmbeddingService>((sp, client) =>
            {
                var geminiOptions = sp.GetRequiredService<IOptions<GeminiOptions>>().Value;
                client.BaseAddress = GeminiOptions.NormalizeBaseUri(geminiOptions.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(60);
            });

            services.AddScoped<ILlmTextClient, ResilientLlmTextClient>();
            services.AddScoped<IRagChatService, RagChatService>();
            services.AddScoped<IFoodConciergeService, FoodConciergeService>();

            return services;
        }

        private static string ResolveRateLimitPartitionKey(HttpContext httpContext, bool preferUser = true)
        {
            if (preferUser && httpContext.User.Identity?.IsAuthenticated == true)
            {
                var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? httpContext.User.FindFirst(ClaimTypes.Email)?.Value
                    ?? httpContext.User.FindFirst("sub")?.Value
                    ?? httpContext.User.FindFirst("email")?.Value;

                if (!string.IsNullOrWhiteSpace(userId))
                {
                    return $"user:{userId}";
                }
            }

            var clientIp = httpContext.Request.Headers["X-Client-IP"].FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(clientIp))
            {
                clientIp = httpContext.Request.Headers["CF-Connecting-IP"].FirstOrDefault()?.Trim();
            }
            if (string.IsNullOrEmpty(clientIp))
            {
                clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            }

            return $"ip:{clientIp}";
        }
    }
}