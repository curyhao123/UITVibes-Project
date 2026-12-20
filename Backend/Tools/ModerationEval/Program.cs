using System.Text.Json;
using Microsoft.Extensions.Options;
using PostService.Configurations;
using PostService.DTOs.Moderation;
using PostService.Enums;
using PostService.ServiceLayer.Implementation;
using PostService.ServiceLayer.Interface;

var datasetPath = args[0];
var outPath = args[1];
var settingsPath = Path.GetFullPath(args[2]);
var cfg = new ConfigurationBuilder()
    .AddJsonFile(settingsPath)
    .AddEnvironmentVariables()
    .Build();

var services = new ServiceCollection();
services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));
services.AddOptions<ModerationOptions>().Bind(cfg.GetSection(ModerationOptions.SectionName));
services.AddOptions<ModerationRuleOptions>().Bind(cfg.GetSection(ModerationRuleOptions.SectionName));
services.AddOptions<ModerationRoutingOptions>().Bind(cfg.GetSection(ModerationRoutingOptions.SectionName));
services.AddOptions<ModerationShadowOptions>().Bind(cfg.GetSection(ModerationShadowOptions.SectionName));
services.AddOptions<DeepSeekOptions>().Bind(cfg.GetSection(DeepSeekOptions.SectionName));
services.AddSingleton<IModerationResponseParser, ModerationResponseParser>();
services.AddSingleton<IModerationPromptBuilder, ModerationPromptBuilder>();
services.AddSingleton<IModerationDecisionEvaluator, ModerationDecisionEvaluator>();
services.AddSingleton<ModerationRuleFilter>();
services.AddSingleton<IModerationMetrics, ModerationMetrics>();
services.AddHttpClient(LlmModerationService.HttpClientName, (sp, client) =>
{
    var o = sp.GetRequiredService<IOptions<DeepSeekOptions>>().Value;
    client.BaseAddress = new Uri(o.BaseUrl);
    client.DefaultRequestHeaders.Add("Authorization", $"Bearer {o.ApiKey}");
    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
}).AddStandardResilienceHandler();
// LLM-only: same LlmModerationService, rule step disabled.
services.AddSingleton<ILlmModerationService>(sp => new LlmModerationService(
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<IModerationPromptBuilder>(),
    sp.GetRequiredService<IModerationResponseParser>(),
    sp.GetRequiredService<IModerationDecisionEvaluator>(),
    new NoRules(),
    sp.GetRequiredService<IOptions<DeepSeekOptions>>(),
    sp.GetRequiredService<IOptions<ModerationRoutingOptions>>(),
    sp.GetRequiredService<IOptions<ModerationShadowOptions>>(),
    sp.GetRequiredService<IModerationMetrics>(),
    sp.GetRequiredService<ILogger<LlmModerationService>>()));
var sp = services.BuildServiceProvider();
var rules = sp.GetRequiredService<ModerationRuleFilter>();
var llm = sp.GetRequiredService<ILlmModerationService>();

var items = JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(datasetPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
var results = new List<object>();
var sem = new SemaphoreSlim(4);
var tasks = items.Select(async it =>
{
    await sem.WaitAsync();
    try
    {
        var rule = rules.Evaluate(it.Text, ModerationTargetType.Post);
        var r = await llm.ModerateAsync(it.Text, ModerationTargetType.Post, Guid.NewGuid());
        lock (results) results.Add(new
        {
            it.Id,
            it.Cat,
            it.Gold,
            Rule = rule?.Status.ToString(),
            Llm = r.Status.ToString(),
            LlmSource = r.Source.ToString(),
            r.InternalReasonCode,
            r.Categories,
            r.Severity,
            r.Confidence,
            r.LatencyMs,
            r.PromptTokens,
            r.CompletionTokens,
            r.EstimatedCostUsd
        });
        Console.Error.Write('.');
    }
    finally { sem.Release(); }
});
await Task.WhenAll(tasks);
File.WriteAllText(outPath, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
Console.Error.WriteLine($"\nwrote {results.Count}");

record Item(string Id, string Cat, string Gold, string Text);
class NoRules : IModerationRuleFilter
{
    public ModerationDecisionResult? Evaluate(string content, ModerationTargetType targetType) => null;
}
