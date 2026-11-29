namespace SearchService.DTOs;

public class BlockListRpcResponse
{
    public bool IsSuccess { get; set; }
    public List<Guid> UserIds { get; set; } = [];
}
