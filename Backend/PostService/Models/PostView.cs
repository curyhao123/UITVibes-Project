namespace PostService.Models;

public class PostView
{
    public Guid Id { get; set; }
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public int DwellMs { get; set; }
    public DateTime ViewedAt { get; set; }

    public Post Post { get; set; } = null!;
}
