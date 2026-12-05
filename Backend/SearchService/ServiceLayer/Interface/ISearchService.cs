using SearchService.DTOs;

namespace SearchService.ServiceLayer.Interface;

public interface ISearchService
{
    /// <summary>Tìm kiếm ngữ nghĩa lai (vector + full-text + trigram, RRF, rerank).</summary>
    Task<SearchResponse> SearchAsync(Guid userId, SearchRequest request, CancellationToken ct = default);

    /// <summary>Trả về top đoạn văn kèm điểm rerank gốc để IAnswerService kiểm tra ngưỡng MinRerankScore và đánh số trích dẫn.</summary>
    Task<AskRetrievalResult> RetrieveForAskAsync(Guid userId, string query, CancellationToken ct = default);
}
