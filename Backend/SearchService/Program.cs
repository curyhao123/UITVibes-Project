using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Http.Resilience;
using Npgsql;
using SearchService.Configurations;
using SearchService.Messaging;
using SearchService.Messaging.Implementation;
using SearchService.Messaging.Interface;
using SearchService.Models;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// ===== Database (Postgres + pgvector) =====
builder.AddNpgsqlDbContext<SearchDbContext>("searchdb",
    configureDbContextOptions: options => options.UseNpgsql(npgsql => npgsql.UseVector()));

// Connection pool riêng cho các truy vấn raw SQL (hybrid search).
// DbContext dùng MỘT connection cho mọi lệnh, nên khi 3 nhánh tìm kiếm
// (vector / full-text / trigram) chạy song song sẽ đụng nhau và Npgsql ném
// "A command is already in progress". DataSource cấp connection riêng cho
// từng truy vấn nên chạy song song an toàn.
var searchDbConnectionString = builder.Configuration.GetConnectionString("searchdb")
    ?? throw new InvalidOperationException("Connection string 'searchdb' is missing.");
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(searchDbConnectionString));
builder.Services.AddScoped<ISearchDbConnectionProvider, NpgsqlSearchDbConnectionProvider>();

// ===== Embedding (TEI + BAAI/bge-m3) =====
builder.Services.AddOptions<EmbeddingOptions>()
    .Bind(builder.Configuration.GetSection(EmbeddingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var embeddingTimeout = TimeSpan.FromSeconds(
    builder.Configuration.GetValue<int?>($"{EmbeddingOptions.SectionName}:TimeoutSeconds")
    ?? new EmbeddingOptions().TimeoutSeconds);

builder.Services.AddHttpClient(TeiEmbeddingClient.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
}).UseTimeoutResilience(embeddingTimeout);
builder.Services.AddScoped<IEmbeddingClient, TeiEmbeddingClient>();

// ===== Rerank (TEI + BAAI/bge-reranker-v2-m3) =====
builder.Services.AddOptions<RerankOptions>()
    .Bind(builder.Configuration.GetSection(RerankOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var rerankTimeout = TimeSpan.FromSeconds(
    builder.Configuration.GetValue<int?>($"{RerankOptions.SectionName}:TimeoutSeconds")
    ?? new RerankOptions().TimeoutSeconds);

builder.Services.AddHttpClient(TeiRerankClient.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<RerankOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
}).UseTimeoutResilience(rerankTimeout);
builder.Services.AddScoped<IRerankClient, TeiRerankClient>();

// ===== Indexing (RabbitMQ + chunking) =====
builder.AddRabbitMQClient("messaging");

builder.Services.AddOptions<ChunkingOptions>()
    .Bind(builder.Configuration.GetSection(ChunkingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<IChunker, Chunker>();
builder.Services.AddScoped<IPostContentRpcClient, PostContentRpcClient>();
builder.Services.AddScoped<IPostChunkRepository, PostChunkRepository>();
builder.Services.AddScoped<IIndexingService, IndexingService>();
builder.Services.AddSingleton<IReindexJob, ReindexJob>();
builder.Services.AddHostedService<SearchIndexRequestedConsumer>();
builder.Services.AddHostedService<UserBannedConsumer>();
builder.Services.AddScoped<IForYouCandidateService, ForYouCandidateService>();
builder.Services.AddHostedService<ForYouCandidatesRpcConsumer>();

// ===== Search: quyền xem (RPC follow/block sang UserService) =====
builder.AddRedisClient("cache");

builder.Services.AddSingleton<IRpcCaller>(sp => new RpcCaller(
    () => sp.GetRequiredService<RabbitMQ.Client.IConnection>(),
    sp.GetRequiredService<ILogger<RpcCaller>>()));
builder.Services.AddScoped<IUserFollowRpcClient, UserFollowRpcClient>();
builder.Services.AddScoped<IUserBlockRpcClient, UserBlockRpcClient>();
builder.Services.AddSingleton<IRedisCache, RedisCache>();
builder.Services.AddScoped<ISearchVisibilityService, SearchVisibilityService>();

// Xác thực admin bằng JWT (fallback sang header gateway khi chưa cấu hình Jwt:Key).
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddScoped<IAdminIdentityResolver, AdminIdentityResolver>();

// ===== Search: hybrid search + RAG =====
builder.Services.AddOptions<SearchOptions>()
    .Bind(builder.Configuration.GetSection(SearchOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddScoped<ISearchService, HybridSearchService>();
builder.Services.AddScoped<IAnswerService, AnswerService>();
builder.Services.AddScoped<ISearchEvalRunner, SearchEvalRunner>();

// ===== LLM (DeepSeek) cho /search/ask =====
builder.Services.AddOptions<LlmOptions>()
    .Bind(builder.Configuration.GetSection(LlmOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var llmTimeout = TimeSpan.FromSeconds(
    builder.Configuration.GetValue<int?>($"{LlmOptions.SectionName}:TimeoutSeconds")
    ?? new LlmOptions().TimeoutSeconds);

builder.Services.AddHttpClient(LlmClient.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
    // DeepSeek yêu cầu "Authorization: Bearer {apiKey}". Thiếu header này thì server
    // trả 401 và /ask luôn rơi về fallback danh sách bài liên quan.
    if (!string.IsNullOrWhiteSpace(opts.ApiKey))
    {
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", opts.ApiKey);
    }
}).UseTimeoutResilience(llmTimeout);
builder.Services.AddScoped<ILlmClient, LlmClient>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "Search Service API",
        Version = "v1",
        Description = "Semantic search and RAG over UITVibes posts"
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var context = scope.ServiceProvider.GetRequiredService<SearchDbContext>();
        var pending = (await context.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0)
        {
            logger.LogInformation("Applying {Count} migrations for SearchService: {Migrations}",
                pending.Count, string.Join(", ", pending));
            await context.Database.MigrateAsync();
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "An error occurred while migrating the SearchService database.");
        throw;
    }
}

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthorization();

app.MapControllers();

app.Run();

internal static class ResilienceExtensions
{
    // ConfigureHttpClientDefaults' handler ignores named options, so swap it for one bound to this client's timeout.
    public static IHttpClientBuilder UseTimeoutResilience(this IHttpClientBuilder builder, TimeSpan timeout)
    {
#pragma warning disable EXTEXP0001
        builder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.AddStandardResilienceHandler(options =>
        {
            options.AttemptTimeout.Timeout = timeout;
            options.TotalRequestTimeout.Timeout = timeout;
            options.CircuitBreaker.SamplingDuration = timeout * 2;
        });
        return builder;
    }
}
