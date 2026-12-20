using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using SearchService.Configurations;
using SearchService.DTOs;
using SearchService.Enums;
using SearchService.Models;
using SearchService.ServiceLayer.Implementation;
using SearchService.ServiceLayer.Interface;

var eval = JsonSerializer.Deserialize<EvalFile>(File.ReadAllText(args[0]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
var cs = args[2];
var cfg = new ConfigurationBuilder()
    .AddJsonFile(Path.GetFullPath(args[5]))
    .AddInMemoryCollection(new Dictionary<string, string?> { ["Embedding:BaseUrl"] = args[3], ["Rerank:BaseUrl"] = args[4] })
    .Build();

var services = new ServiceCollection();
services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Error));
services.AddOptions<SearchOptions>().Bind(cfg.GetSection(SearchOptions.SectionName));
services.AddOptions<EmbeddingOptions>().Bind(cfg.GetSection(EmbeddingOptions.SectionName));
services.AddOptions<RerankOptions>().Bind(cfg.GetSection(RerankOptions.SectionName));
services.AddHttpClient(TeiEmbeddingClient.HttpClientName, (sp, c) => { var o = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value; c.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds); });
services.AddHttpClient(TeiRerankClient.HttpClientName, (sp, c) => { var o = sp.GetRequiredService<IOptions<RerankOptions>>().Value; c.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds); });
services.AddDbContext<SearchDbContext>(o => o.UseNpgsql(cs, n => n.UseVector()));
services.AddSingleton(_ => NpgsqlDataSource.Create(cs));
services.AddScoped<ISearchDbConnectionProvider, NpgsqlSearchDbConnectionProvider>();
services.AddScoped<PostChunkRepository>();
services.AddScoped<TeiEmbeddingClient>();
services.AddScoped<TeiRerankClient>();
var root = services.BuildServiceProvider();

var configs = new (string Name, bool Keyword, bool Vector, bool Rerank)[]
{
    ("keyword-only", true, false, false),
    ("vector-only", false, true, false),
    ("hybrid-rrf", true, true, false),
    ("hybrid-rerank", true, true, true),
};
var output = new Dictionary<string, object>();
foreach (var c in configs)
{
    using var scope = root.CreateScope();
    var sp = scope.ServiceProvider;
    var repo = new SwitchRepo(sp.GetRequiredService<PostChunkRepository>(), c.Keyword);
    IEmbeddingClient embed = c.Vector ? sp.GetRequiredService<TeiEmbeddingClient>() : new NoEmbed();
    IRerankClient rerank = c.Rerank ? sp.GetRequiredService<TeiRerankClient>() : new NoRerank();
    var search = new HybridSearchService(repo, embed, rerank, new PublicVisibility(),
        sp.GetRequiredService<IOptions<SearchOptions>>(), sp.GetRequiredService<ILogger<HybridSearchService>>());
    var runner = new SearchEvalRunner(search);
    // Warm-up so the first query's cold start doesn't skew latency.
    await search.SearchAsync(eval.ViewerId, new SearchRequest { Query = "khởi động" });
    var perQuery = new List<SearchEvalQueryResult>();
    foreach (var q in eval.Queries)
    {
        var expected = q.ExpectedTargetIds.Distinct().ToList();
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var resp = await search.SearchAsync(eval.ViewerId, new SearchRequest { Query = q.Query, Limit = eval.Limit });
        var ms = (int)System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var retrieved = resp.Items.Select(i => i.TargetId).Distinct().ToList();
        var rank = retrieved.FindIndex(expected.Contains) + 1;
        perQuery.Add(new SearchEvalQueryResult { Query = q.Query, Category = q.Category, ExpectedTargetIds = expected, RetrievedTargetIds = retrieved, FirstRelevantRank = rank, LatencyMs = ms, UsedFallback = resp.IsFallback });
    }
    output[c.Name] = new { Report = runner.BuildReport(perQuery), PerQuery = perQuery.Select(r => new { r.Query, r.Category, r.FirstRelevantRank, r.LatencyMs, Labelled = r.ExpectedTargetIds.Count > 0 }) };
    Console.Error.WriteLine($"{c.Name}: done");
}
File.WriteAllText(args[1], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

record EvalFile(Guid ViewerId, int Limit, List<SearchEvalQuery> Queries);

class SwitchRepo(PostChunkRepository inner, bool keyword) : IPostChunkRepository
{
    public Task ReplaceAsync(Guid a, ChunkTargetType b, IReadOnlyList<PostChunk> c, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<int> RemoveAsync(Guid a, ChunkTargetType b, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<int> RemoveIndexedBeforeAsync(DateTime a, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<int> RemoveByAuthorAsync(Guid a, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<ChunkCandidate>> SearchByVectorAsync(float[] e, VisibilityFilter f, ChunkTargetType? t, int l, CancellationToken ct = default) => inner.SearchByVectorAsync(e, f, t, l, ct);
    public Task<IReadOnlyDictionary<Guid, float[]>> GetPostEmbeddingsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) => inner.GetPostEmbeddingsAsync(ids, ct);
    public Task<IReadOnlyList<(Guid PostId, double Similarity)>> SearchSimilarPostsAsync(float[] e, VisibilityFilter f, IReadOnlyCollection<Guid> x, DateTime s, int l, CancellationToken ct = default) => inner.SearchSimilarPostsAsync(e, f, x, s, l, ct);
    public Task<IReadOnlyList<ChunkCandidate>> SearchByFullTextAsync(string q, VisibilityFilter f, ChunkTargetType? t, int l, CancellationToken ct = default) =>
        keyword ? inner.SearchByFullTextAsync(q, f, t, l, ct) : Task.FromResult<IReadOnlyList<ChunkCandidate>>([]);
    public Task<IReadOnlyList<ChunkCandidate>> SearchByTrigramAsync(string q, VisibilityFilter f, ChunkTargetType? t, int l, CancellationToken ct = default) =>
        keyword ? inner.SearchByTrigramAsync(q, f, t, l, ct) : Task.FromResult<IReadOnlyList<ChunkCandidate>>([]);
}
// Mirrors the TEI-down path: HybridSearchService catches the failure and searches without a vector.
class NoEmbed : IEmbeddingClient
{
    public int Dimensions => 1024;
    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default) => throw new HttpRequestException("disabled");
    public Task<float[]> EmbedAsync(string text, CancellationToken ct = default) => throw new HttpRequestException("disabled");
}
// Mirrors the rerank-down path: results keep their RRF order.
class NoRerank : IRerankClient
{
    public Task<IReadOnlyList<RerankResult>> RerankAsync(string q, IReadOnlyList<string> t, CancellationToken ct = default) => throw new HttpRequestException("disabled");
}
class PublicVisibility : ISearchVisibilityService
{
    public Task<VisibilityFilter> GetFilterAsync(Guid userId, CancellationToken ct = default) => Task.FromResult(new VisibilityFilter(userId, [], []));
}
