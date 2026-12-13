namespace PostService.DTOs;

public class RecordPostViewsRequest
{
    public List<PostViewEntry> Views { get; set; } = [];
}

public class PostViewEntry
{
    public Guid PostId { get; set; }
    public int DwellMs { get; set; }
}
