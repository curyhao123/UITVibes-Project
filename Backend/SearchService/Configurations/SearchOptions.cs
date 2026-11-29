using System.ComponentModel.DataAnnotations;

namespace SearchService.Configurations;

public class SearchOptions
{
    public const string SectionName = "Search";

    [Range(1, 200)]
    public int VectorTopK { get; set; } = 50;

    [Range(1, 200)]
    public int KeywordTopK { get; set; } = 50;

    [Range(1, 200)]
    public int RrfK { get; set; } = 60;

    [Range(1, 100)]
    public int RerankTopN { get; set; } = 20;

    [Range(1, 50)]
    public int SearchTopK { get; set; } = 10;

    [Range(1, 20)]
    public int AskTopK { get; set; } = 5;

    [Range(0.0, 1.0)]
    public double MinRerankScore { get; set; } = 0.3;

    [Range(1, 60)]
    public int FilterCacheMinutes { get; set; } = 5;
}