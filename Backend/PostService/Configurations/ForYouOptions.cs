using System.ComponentModel.DataAnnotations;

namespace PostService.Configurations;

public class ForYouOptions
{
    public const string SectionName = "ForYou";

    public bool PersonalizationEnabled { get; set; } = true;

    [Range(0, 10)]
    public double AuthorWeight { get; set; } = 0.5;

    [Range(0, 10)]
    public double HashtagWeight { get; set; } = 0.3;

    [Range(0, 10)]
    public double FollowWeight { get; set; } = 0.5;

    [Range(0, 10)]
    public double SemanticWeight { get; set; } = 1.0;
}
