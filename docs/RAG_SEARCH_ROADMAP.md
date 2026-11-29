# RAG / Semantic Search Roadmap — UITVibes

> Tài liệu này là **nguồn sự thật duy nhất** về tiến độ tính năng tìm kiếm ngữ nghĩa (RAG) của UITVibes.
> Mỗi lần làm việc mới về search, **đọc file này trước** để biết đã xong tới đâu,
> đọc mục "Checklist" ở cuối để biết việc tiếp theo, và **cập nhật file này** khi làm xong một bước.

**Ngày cập nhật:** 2026-11-24
**Đã xong:** 4.3.1 (TEI embedding/rerank) · 4.3.2 (pgvector + `post_chunks`) · 4.3.3 (indexing theo event + backfill)
**Tiếp theo:** 4.3.4 — Hybrid search và trích dẫn (bước cuối, xem mục 4)
**Plan gốc:** [Design doc](https://claude.ai/artifact/U5jvbScAAAkSCmyVKSgids) — plan gồm 4 bước (4.3.1 → 4.3.4)

---

## 0. Bối cảnh kiến trúc (đọc trước khi sửa code)

| Thành phần | Vai trò trong search |
|---|---|
| `SearchService` | Service mới: client TEI (embed + rerank), bảng `post_chunks` (pgvector), consumer index, job backfill, API search. |
| `PostService` | Nguồn dữ liệu gốc. `SearchIndexChangeInterceptor` báo thay đổi; RPC `search.post.get` / `search.post.export` cung cấp nội dung. Quyết định bài nào "tìm kiếm được". |
| `tei-embed` / `tei-rerank` | Container Hugging Face TEI (`cpu-1.8`) chạy `BAAI/bge-m3` (1024 chiều) và `BAAI/bge-reranker-v2-m3`. Model nằm trong volume `tei-embed-data` / `tei-rerank-data`. |
| `postgres` | Dùng chung server với các service khác, image `pgvector/pgvector:0.8.7-pg17-trixie`, database riêng `searchdb`. |
| `ApiService` (gateway) | Route `/search/{**catch-all}` → SearchService `/api/search/{**catch-all}`; bắt buộc JWT. |

### Luồng dữ liệu (luôn giữ nguyên hướng này)

```
PostService (đăng/sửa/duyệt/ẩn/xoá Post, Reel)
   │ SaveChangesAsync
   ▼
SearchIndexChangeInterceptor ──► SearchIndexPublisher ──► queue "search.index.requested" (durable)
   (chỉ gửi {TargetId, TargetType})   (connection dùng chung, 2s timeout)          │
                                                                                  ▼
                                                        SearchService: SearchIndexRequestedConsumer
                                                                                  │
                                                                                  ▼
                                    IndexingService ──RPC search.post.get──► PostService (trạng thái mới nhất)
                                          │
                       Searchable? ──không──► xoá các đoạn của bài
                                          │ có
                                          ▼
                                    Chunker ─► TEI /embed ─► thay toàn bộ đoạn của bài (1 transaction) ─► post_chunks

Admin: POST /search/admin/reindex ─► ReindexJob ─RPC search.post.export (keyset)─► index lại tất cả ─► dọn đoạn cũ
```

---

## 1. Bước 4.3.1 — SearchService + client TEI ✅ (commit `8f89cd5`, PR #68)

- Project `SearchService` (.NET 8, ServiceDefaults, Swagger, `/health`).
- `IEmbeddingClient` / `TeiEmbeddingClient`: tự chia batch (`MaxBatchSize` 32), giữ thứ tự, kiểm tra đủ 1024 chiều, lỗi gói thành `EmbeddingServiceException`.
- `IRerankClient` / `TeiRerankClient`: điểm 0–1 (`raw_scores = false`), sắp giảm dần.
- Endpoint thử chỉ bật ở Development: `POST /api/search/dev/embed`, `POST /api/search/dev/rerank`.
- AppHost: container `tei-embed`, `tei-rerank` với `--max-batch-tokens 4096 --max-client-batch-size 32 --auto-truncate`.
  **Lý do:** mặc định 16384 làm warmup trên CPU tốn ~16 GB RAM và bị OOM kill (exit 137).
- Đo thực tế (CPU): embed ~100–170 ms/lần, rerank ~350 ms/lần; mỗi container ~6 GB RAM.

## 2. Bước 4.3.2 — pgvector, bảng, index, migration ✅ (commit `d88a9a0`)

- `postgres` đổi image sang `pgvector/pgvector:0.8.7-pg17-trixie` (dùng chung server, thêm database `searchdb`).
  **Lý do chọn bản trixie:** `postgres:17.6` cũ chạy Debian trixie (glibc 2.41); bản `pg17` mặc định là bookworm (glibc 2.36) → lệch collation trên volume `postgres_data`.
- Bảng `post_chunks`: `id`, `target_id`, `target_type` (smallint), `chunk_index`, `content`, `embedding vector(1024)`, `search_tsv` (generated), `author_id`, `visibility`, `hashtags text[]`, `created_at`, `indexed_at`, `embedding_model`.
- Index: unique `(target_id, target_type, chunk_index)`, `author_id`, HNSW `vector_cosine_ops` (m=16, ef_construction=64), GIN `search_tsv`, GIN trigram `content`.
- Hàm `f_unaccent` (IMMUTABLE) vì `unaccent()` gốc không dùng được trong generated column → tìm "lich thi" khớp "Lịch thi".
- Số chiều lấy từ một chỗ: `EmbeddingOptions.DefaultDimensions`.

## 3. Bước 4.3.3 — Indexing theo event + backfill ✅ (commit `a31257e`, branch `feat/rag-4.3.3-indexing`)

### PostService
- `SearchIndexChangeInterceptor` (EF SaveChanges interceptor): bắt Post (`ModerationStatus`, `Visibility`, `IsDeleted`, `Content`) và Reel (`ModerationStatus`, `Caption`), thêm/xoá. Like/view không tạo event; SaveChanges lỗi không tạo event.
  **Lý do không dùng `content.moderated`:** event đó không được bắn khi AI duyệt bình thường, và trạng thái bài đổi ở rất nhiều nơi.
- `SearchIndexPublisher` (singleton): dùng `IConnection` singleton của Aspire (lấy lười trong `try`), mỗi lần SaveChanges mở 1 channel, **không bao giờ đóng connection**, timeout 2s, lỗi chỉ log (không retry).
- `SearchDocumentService` + `SearchPostRpcConsumer`: RPC `search.post.get` và `search.post.export` (keyset theo `(CreatedAt, Id)`).
- Quy tắc **tìm kiếm được** (chỉ ở PostService): Post chưa xoá, là bài gốc, `Approved`, visibility `Public` hoặc `Followers`; Reel `Approved`.

### SearchService
- `Chunker`: tách câu/xuống dòng, ~1600 ký tự (≈400 token) mỗi đoạn, chồng lấn ~200 ký tự, tiền tố hashtag; cấu hình ở mục `Chunking`.
- `IndexingService`: luôn hỏi lại trạng thái mới nhất → index hoặc xoá (event sai thứ tự/lặp vô hại). RPC timeout → ném lỗi, **không xoá**. Embed xong mới ghi DB.
- `PostChunkRepository`: xoá + ghi trong 1 transaction, bọc trong EF execution strategy.
- `SearchIndexRequestedConsumer`: prefetch 1; lỗi → chờ 10s rồi publish lại với header `x-search-attempt` (tối đa 5), không nack-requeue để tránh vòng lặp nóng.
- `ReindexJob` + `SearchAdminController`: `POST/GET /api/search/admin/reindex` (202 / 409 / 401 / 403). Chạy trọn vẹn không lỗi thì xoá đoạn có `indexed_at` cũ hơn lúc bắt đầu.

### Gateway, AppHost, Postman
- Gateway: `search-route` + `search-cluster`; AppHost `apiservice.WithReference(searchService)` **không WaitFor** (SearchService chờ TEI tải model).
- `route-metadata.json`: folder "SearchService" trong export Postman (`GET /gateway/export/postman`).

### Kiểm thử
- 219 test (thêm chunker, indexing, reindex job, header retry, publisher, interceptor, quy tắc searchable).
- Đã kiểm tra thật: migration trên container tạm; `POST /search/dev/embed` qua gateway → 200, 1024 chiều.
- **Chưa** kiểm tra end-to-end "đăng bài → được duyệt → có dòng trong `post_chunks`" (xem mục 7).

---

## 4. Bước 4.3.4 — Hybrid search và trích dẫn (bước cuối của plan)

### Backend — `ISearchService` (`GET /api/search`, gateway `/search`)
- **Lấy ứng viên** (song song):
  - vector: top 50 theo HNSW cosine (`embedding <=> query_vector`);
  - full-text: top 50 theo `ts_rank` trên `search_tsv` (`plainto_tsquery('simple', f_unaccent(q))`);
  - trigram: `pg_trgm` `word_similarity` trên `content`.
- **Gộp** bằng RRF (k = 60) → **rerank** top 20 bằng `bge-reranker-v2-m3` → giữ top **10** cho `/search`, top **5** cho `/ask`.
- **Lọc quyền xem trong SQL, trước rerank/LLM**:
  - `Public`: ai cũng thấy;
  - `Followers`: chỉ khi người tìm follow tác giả hoặc chính là tác giả (RPC follow như `IUserFollowRpcClient`);
  - loại tác giả có quan hệ block **hai chiều** — RPC **mới** ở UserService: `user.block.list.get`;
  - danh sách follow/block cache Redis 5 phút; RPC lỗi → coi như không follow ai (an toàn).
- **Fallback:** TEI chết → `/search` chỉ dùng full-text (+ trigram).

### Backend — `IAnswerService` (`POST /api/search/ask`, gateway `/search/ask`)
- Viết lại câu hỏi bằng DeepSeek (query rewrite), cache Redis.
- Prompt gồm các đoạn đánh số `[1]`–`[5]`, mỗi đoạn bọc trong `<<<` `>>>`; chỉ được trả lời từ các đoạn đó, có trích dẫn `[n]`.
- Điểm rerank cao nhất < `MinRerankScore` (0.3) → trả "không tìm thấy", không gọi LLM.
- Kiểm tra trích dẫn sau khi sinh: map `[n]` → `postId`, bỏ trích dẫn không hợp lệ.
- Trả kết quả dạng stream SSE.
- **Fallback:** DeepSeek chết → `/ask` trả danh sách bài liên quan thay cho câu trả lời.

### Cấu hình — mục `Search`
| Key | Giá trị |
|---|---|
| `VectorTopK` / `KeywordTopK` | 50 / 50 |
| `RrfK` | 60 |
| `RerankTopN` | 20 |
| `SearchTopK` / `AskTopK` | 10 / 5 |
| `MinRerankScore` | 0.3 |
| `FilterCacheMinutes` | 5 |

### Frontend
- Màn hình search: tab **"Bài viết"** dùng `/search`.
- Màn hình **"Hỏi UITVibes"** dùng `/ask`, hiển thị chip trích dẫn, bấm vào mở bài viết.
- Type trong `frontend/services/backendTypes.ts`; cập nhật `route-metadata.json` (Postman) cho endpoint mới.

### Đánh giá (5.3)
- ~100 câu truy vấn tiếng Việt (có câu không dấu, viết tắt), gắn nhãn `postId` đúng.
- So sánh keyword-only, vector-only, hybrid, hybrid + rerank theo Recall@5, Recall@10, MRR, p95 latency.
- Chấm tay 30 câu trả lời của `/ask` về độ đúng và độ trung thành với nguồn (faithfulness).

---

## 5. Nguyên tắc bắt buộc khi làm tiếp (không được phá)

1. **PostService là nguồn sự thật** và là nơi duy nhất quyết định "tìm kiếm được". SearchService chỉ là bản sao, có thể xoá sạch và backfill lại.
2. **Event chỉ mang ID.** SearchService luôn hỏi lại trạng thái mới nhất qua RPC trước khi index/xoá.
3. **Không bao giờ xoá index khi không chắc chắn** (RPC timeout, TEI lỗi) — ném lỗi để retry/backfill.
4. **Publish event không được làm fail nghiệp vụ** (try/catch + timeout); mất event thì backfill bù.
5. **Không đóng/dispose `IConnection` singleton** của Aspire; mỗi lần publish dùng channel riêng.
6. **Không chia sẻ enum/model giữa service** — SearchService có bản riêng (`ChunkTargetType`, `ChunkVisibility` giữ cùng giá trị với PostService).
7. **Đổi model embedding ⇒ đổi `EmbeddingOptions.DefaultDimensions` + migration cột `vector(N)` + reindex toàn bộ.**
8. Theo `.claude/CLAUDE.md` và `Backend/CONVENTIONS.md`: comment tối thiểu, mỗi enum một file trong `Enums/`, không commit/push khi chưa hỏi.

---

## 6. Vấn đề còn mở / nợ kỹ thuật

| # | Vấn đề | Ảnh hưởng | Hướng xử lý |
|---|---|---|---|
| 1 | Gateway không xoá header `X-User-Id` / `X-User-Role` do client gửi (YARP copy rồi `TryAdd` thêm). | User đã đăng nhập có thể giả `X-User-Role: Admin` với các endpoint chỉ tin header: `PostController` (`post-report`, `resolve`, `reject`) và `SearchAdminController` (reindex). `ModerationController` **an toàn** vì dùng `AdminIdentityResolver` (verify JWT). | Xoá 3 header ở đầu request transform của gateway; hoặc cho SearchService verify JWT như `AdminIdentityResolver`. **Chưa làm theo quyết định 2026-11-24.** |
| 2 | Nhánh SignalR `/hubs` của gateway đọc `access_token` bằng `ReadJwtToken` (không kiểm tra chữ ký). | Có thể giả danh khi kết nối hub. | Để JwtBearer validate token từ query (`OnMessageReceived`). **Chưa làm.** |
| 3 | User bị ban: bài của họ chưa tự rời index. | Bài của user bị ban vẫn tìm thấy tới khi có event từng bài hoặc backfill. | Consumer `user.banned` ở SearchService (xoá theo `author_id`) hoặc lọc khi search. |
| 4 | Publish thẳng không retry. | RabbitMQ lỗi lúc SaveChanges → mất event của lần đó. | Chạy backfill định kỳ; nếu cần tuyệt đối thì Outbox table. |
| 5 | Endpoint reindex chỉ gọi tay. | Phải nhớ chạy sau sự cố. | Có thể thêm lịch chạy định kỳ (ví dụ hằng đêm). |

---

## 7. Vận hành & kiểm tra

- Chạy: `cd Backend && dotnet run --project UITVibes-Microservices.AppHost`. Lần đầu TEI tải ~2.3 GB mỗi model (~20 phút tuỳ mạng).
- Kiểm tra index sau khi đăng một bài và bài được duyệt (pgAdmin, database `searchdb`):
  ```sql
  SELECT target_id, chunk_index, left(content, 80), vector_dims(embedding), indexed_at
  FROM post_chunks ORDER BY indexed_at DESC LIMIT 20;
  ```
  Log SearchService: `Indexed Post <id> into N chunks`.
- Backfill (token Admin): `POST {{gatewayUrl}}/search/admin/reindex`, theo dõi bằng `GET` cùng URL.
- Thử TEI: `POST {{gatewayUrl}}/search/dev/embed` / `/search/dev/rerank` (chỉ Development).
- Postman: tải collection ở `GET http://localhost:5512/gateway/export/postman`.
- Kiểm tra trước khi push (giống CI): `dotnet format --verify-no-changes`, `dotnet build -c Release`, `dotnet test`; frontend `npm run lint`, `npx tsc --noEmit`.

---

## 8. Checklist trạng thái (cập nhật file này mỗi lần làm xong việc)

- [x] 4.3.1 SearchService + client TEI embed/rerank + endpoint dev
- [x] 4.3.1 AppHost TEI với tham số chống OOM
- [x] 4.3.2 pgvector (image trixie), `searchdb`, bảng `post_chunks`, index HNSW/GIN/trigram, `f_unaccent`
- [x] 4.3.3 Interceptor + publisher `search.index.requested`
- [x] 4.3.3 RPC `search.post.get` / `search.post.export`
- [x] 4.3.3 Chunker, IndexingService, consumer có retry, ReindexJob + admin API
- [x] 4.3.3 Route gateway `/search`, Postman export
- [ ] 4.3.3 Kiểm tra end-to-end trên AppHost (đăng bài → có dòng trong `post_chunks`)
- [ ] 4.3.4 `ISearchService`: vector + full-text + trigram, RRF k=60, rerank top 20, `GET /api/search`
- [ ] 4.3.4 Lọc quyền xem (Public/Followers, block hai chiều) + RPC mới `user.block.list.get` + cache Redis 5 phút
  - [x] RPC `user.block.list.get` (UserService `BlockListRpcConsumer`, trả `IsSuccess` để phân biệt lỗi với danh sách rỗng) + `UserFollowRpcClient` / `UserBlockRpcClient` / `RpcCaller` ở SearchService (IConnection dùng chung, timeout 3s, timeout → null)
  - [ ] Cache Redis 5 phút, quyết định xử lý khi RPC block lỗi (hiện `SearchVisibilityService` vẫn coi là rỗng), filter trong SQL
- [ ] 4.3.4 `IAnswerService`: query rewrite, prompt đánh số, ngưỡng 0.3, kiểm tra trích dẫn, SSE, `POST /api/search/ask`
- [ ] 4.3.4 Fallback TEI (full-text only) và DeepSeek (trả danh sách bài)
- [ ] 4.3.4 Frontend: tab "Bài viết" + màn hình "Hỏi UITVibes" có chip trích dẫn
- [ ] 5.3 Đánh giá: 100 truy vấn (Recall@5/10, MRR, p95), chấm tay 30 câu `/ask`
- [ ] Xử lý vấn đề mở #1–#3 (mục 6)

---

## 9. Tài liệu liên quan

- [Design doc RAG / Search](https://claude.ai/artifact/U5jvbScAAAkSCmyVKSgids) — plan gốc 4 bước.
- `.claude/CLAUDE.md` — quy tắc làm việc, danh sách service và queue.
- `Backend/CONVENTIONS.md` — convention backend, bảng queue/RPC.
- `docs/AI_MODERATION_ROADMAP.md` — hệ thống kiểm duyệt (nguồn trạng thái `Approved` mà search dựa vào).
